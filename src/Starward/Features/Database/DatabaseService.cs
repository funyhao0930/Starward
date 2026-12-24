using Dapper;
using Microsoft.Data.Sqlite;
using SharpSevenZip;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.IO.Hashing;
using System.Linq;
using System.Text;
using System.Threading;

namespace Starward.Features.Database;

internal static class DatabaseService
{


    private static string _databasePath;


    private static string _connectionString;


    private static Lock _lock = new();


    static DatabaseService()
    {
        SqlMapper.AddTypeHandler(new DapperSqlMapper.DateTimeOffsetHandler());
        SqlMapper.AddTypeHandler(new DapperSqlMapper.TravelersDiaryPrimogemsMonthGroupStatsListHandler());
        SqlMapper.AddTypeHandler(new DapperSqlMapper.TrailblazeCalendarMonthDataGroupByListHandler());
        SqlMapper.AddTypeHandler(new DapperSqlMapper.StringListHandler());
        SqlMapper.AddTypeHandler(new DapperSqlMapper.GameBizHandler());
    }




    public static SqliteConnection CreateConnection()
    {
        var con = new SqliteConnection(_connectionString);
        con.Open();
        return con;
    }



    public static void SetDatabase(string folder)
    {
        if (Directory.Exists(folder))
        {
            _databasePath = Path.GetFullPath(Path.Combine(folder, "StarwardDatabase.db"));
            _connectionString = $"DataSource={_databasePath};";
            InitializeDatabase();
        }
    }



    private static void InitializeDatabase()
    {
        lock (_lock)
        {
            using var con = CreateConnection();
            int version = con.QueryFirstOrDefault<int>("PRAGMA USER_VERSION;");
            if (version == 0)
            {
                con.Execute("PRAGMA JOURNAL_MODE = WAL;");
            }
            foreach (var sql in DatabaseSqls.Skip(version))
            {
                con.Execute(sql);
            }
        }
    }



    public static void BackupDatabase(string file)
    {
        using var backupCon = new SqliteConnection($"DataSource={file}; Pooling=False;");
        backupCon.Open();
        using var con = CreateConnection();
        con.Execute("VACUUM;", commandType: CommandType.Text);
        con.BackupDatabase(backupCon);
    }



    /// <summary>
    /// 每 7 天自动备份一次，只保留最近一份。
    /// <para/>
    /// 放在 Roaming 而不是 Local：卸载时没勾选保留缓存，会删掉整个 Local\Starward，备份也跟着没了。
    /// 文件名带数据文件夹的哈希，多个 Starward（安装版、免安装版）各备份各的，不会互相挡掉或删掉。
    /// </summary>
    public static void AutoBackupToAppData()
    {
        try
        {
#if DEBUG
            return;
#endif
#pragma warning disable CS0162 // 检测到无法访问的代码
            string folder = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Starward\DatabaseBackup");
            AutoBackup(folder, _databasePath, TimeSpan.FromDays(7));
#pragma warning restore CS0162 // 检测到无法访问的代码
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }



    private static void AutoBackup(string folder, string databasePath, TimeSpan interval)
    {
        Directory.CreateDirectory(folder);
        string hash = Convert.ToHexStringLower(XxHash3.Hash(Encoding.UTF8.GetBytes(databasePath.ToUpperInvariant())));
        string prefix = $"StarwardDatabase_AutoBackup_{hash}_";
        // 先清掉上次中断留下的半成品，放在最后的话，每次都失败就每次多留一份完整的数据库
        foreach (string item in Directory.GetFiles(folder, $"{prefix}*").Where(x => !x.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                File.Delete(item);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }
        string? last = Directory.GetFiles(folder, $"{prefix}*.7z").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
        if (last is not null && DateTime.Now - File.GetLastWriteTime(last) <= interval)
        {
            return;
        }
        string file = Path.Combine(folder, $"{prefix}{DateTime.Now:yyyyMMdd_HHmmss}.db");
        string archive = Path.ChangeExtension(file, ".7z");
        string archive_tmp = archive + ".tmp";
        BackupDatabase(file);
        new SharpSevenZipCompressor().CompressFiles(archive_tmp, file);
        File.Move(archive_tmp, archive, true);
        File.Delete(file);
        if (last is not null)
        {
            File.Delete(last);
        }
    }




    private class KVT
    {

        public KVT() { }


        public KVT(string key, string value, DateTime time)
        {
            Key = key;
            Value = value;
            Time = time;
        }

        public string Key { get; set; }

        public string Value { get; set; }

        public DateTime Time { get; set; }
    }





    public static T? GetValue<T>(string key, out DateTime time, T? defaultValue = default)
    {
        time = DateTime.MinValue;
        try
        {
            using var con = CreateConnection();
            var kvt = con.QueryFirstOrDefault<KVT>("SELECT * FROM KVT WHERE Key = @key LIMIT 1;", new { key });
            if (kvt != null)
            {
                time = kvt.Time;
                var converter = TypeDescriptor.GetConverter(typeof(T));
                if (converter == null)
                {
                    return defaultValue;
                }
                return (T?)converter.ConvertFromString(kvt.Value);
            }
            else
            {
                return defaultValue;
            }
        }
        catch
        {
            return defaultValue;
        }
    }



    public static bool TryGetValue<T>(string key, out T? result, out DateTime time, T? defaultValue = default)
    {
        result = defaultValue;
        time = DateTime.MinValue;
        try
        {
            using var con = CreateConnection();
            var kvt = con.QueryFirstOrDefault<KVT>("SELECT * FROM KVT WHERE Key = @key LIMIT 1;", new { key });
            if (kvt != null)
            {
                time = kvt.Time;
                var converter = TypeDescriptor.GetConverter(typeof(T));
                if (converter == null)
                {
                    return false;
                }
                result = (T?)converter.ConvertFromString(kvt.Value);
                return true;
            }
            else
            {
                return false;
            }
        }
        catch
        {
            return false;
        }
    }



    public static void SetValue<T>(string key, T value, DateTime? time = null)
    {
        try
        {
            using var con = CreateConnection();
            con.Execute("INSERT OR REPLACE INTO KVT (Key, Value, Time) VALUES (@Key, @Value, @Time);", new KVT(key, value?.ToString() ?? "", time ?? DateTime.Now));

        }
        catch { }
    }





    #region Database Structure


    private static readonly List<string> DatabaseSqls =
    [
        Sql_v1,
        Sql_v2,
        Sql_v3,
        Sql_v4,
        Sql_v5,
        Sql_v6,
        Sql_v7,
        Sql_v8,
        Sql_v9,
        Sql_v10,
        Sql_v11,
        Sql_v12,
        Sql_v13,
        Sql_v14,
        Sql_v15,
        Sql_v16,
        Sql_v17,
        Sql_v18,
        Sql_v19,
        Sql_v20,
        Sql_v21,
        Sql_v22,
        Sql_v23,
        Sql_v24,
        Sql_v25,
        Sql_v26,
        Sql_v27,
        Sql_v28,
        Sql_v29,
        Sql_v30,
        Sql_v31,
        Sql_v32,
    ];


    private const string Sql_v1 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS KVT
        (
            Key   TEXT NOT NULL PRIMARY KEY,
            Value TEXT NOT NULL,
            Time  TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS GameAccount
        (
            SHA256  TEXT    NOT NULL PRIMARY KEY,
            GameBiz INTEGER NOT NULL,
            Uid     INTEGER NOT NULL,
            Name    TEXT    NOT NULL,
            Value   BLOB    NOT NULL,
            Time    TEXT    NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_GameAccount_GameBiz ON GameAccount (GameBiz);

        CREATE TABLE IF NOT EXISTS GachaLogUrl
        (
            GameBiz INTEGER NOT NULL,
            Uid     INTEGER NOT NULL,
            Url     TEXT    NOT NULL,
            Time    TEXT    NOT NULL,
            PRIMARY KEY (GameBiz, Uid)
        );

        CREATE TABLE IF NOT EXISTS GenshinGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_Id ON GenshinGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_RankType ON GenshinGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_GachaType ON GenshinGachaItem (GachaType);

        CREATE TABLE IF NOT EXISTS StarRailGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            GachaId   INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_Id ON StarRailGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_RankType ON StarRailGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_GachaType ON StarRailGachaItem (GachaType);

        PRAGMA USER_VERSION = 1;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v2 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS PlayTimeItem
        (
            TimeStamp INTEGER PRIMARY KEY,
            GameBiz   INTEGER NOT NULL,
            Pid       INTEGER NOT NULL,
            State     INTEGER NOT NULL,
            CursorPos INTEGER NOT NULL,
            Message   TEXT
        );
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_GameBiz ON PlayTimeItem(GameBiz);
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_Pid ON PlayTimeItem(Pid);
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_State ON PlayTimeItem(State);

        PRAGMA USER_VERSION = 2;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v3 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GameAccount_dg_tmp
        (
            SHA256  TEXT    NOT NULL,
            GameBiz INTEGER NOT NULL,
            Uid     INTEGER NOT NULL,
            Name    TEXT    NOT NULL,
            Value   BLOB    NOT NULL,
            Time    TEXT    NOT NULL,
            PRIMARY KEY (SHA256, GameBiz)
        );

        INSERT INTO GameAccount_dg_tmp(SHA256, GameBiz, Uid, Name, Value, Time)
        SELECT SHA256, GameBiz, Uid, Name, Value, Time
        FROM GameAccount;

        DROP TABLE IF EXISTS GameAccount;
        ALTER TABLE GameAccount_dg_tmp RENAME TO GameAccount;
        CREATE INDEX IF NOT EXISTS IX_GameAccount_GameBiz ON GameAccount (GameBiz);

        PRAGMA USER_VERSION = 3;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v4 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS Setting
        (
            Key   TEXT NOT NULL PRIMARY KEY,
            Value TEXT
        );

        CREATE TABLE IF NOT EXISTS GameRecordUser
        (
            Uid       INTEGER NOT NULL,
            IsHoyolab INTEGER NOT NULL,
            Nickname  TEXT,
            Avatar    TEXT,
            Introduce TEXT,
            Gender    INTEGER NOT NULL,
            AvatarUrl TEXT,
            Pendant   TEXT,
            Cookie    TEXT,
            PRIMARY KEY (Uid, IsHoyolab)
        );

        CREATE TABLE IF NOT EXISTS GameRecordRole
        (
            Uid        INTEGER NOT NULL,
            GameBiz    TEXT    NOT NULL,
            Nickname   TEXT,
            Level      INTEGER NOT NULL,
            Region     TEXT    NOT NULL,
            RegionName TEXT,
            Cookie     TEXT,
            PRIMARY KEY (Uid, GameBiz)
        );
        CREATE INDEX IF NOT EXISTS IX_GameRecordRole_GameBiz ON GameRecordRole (GameBiz);

        CREATE TABLE IF NOT EXISTS SpiralAbyssInfo
        (
            Uid              INTEGER NOT NULL,
            ScheduleId       INTEGER NOT NULL,
            StartTime        TEXT    NOT NULL,
            EndTime          TEXT    NOT NULL,
            TotalBattleCount INTEGER NOT NULL,
            TotalWinCount    INTEGER NOT NULL,
            MaxFloor         TEXT,
            TotalStar        INTEGER NOT NULL,
            Value            TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_SpiralAbyssInfo_ScheduleId ON SpiralAbyssInfo (ScheduleId);

        CREATE TABLE IF NOT EXISTS TravelersDiaryMonthData
        (
            Uid                   INTEGER NOT NULL,
            Year                  INTEGER NOT NULL,
            Month                 INTEGER NOT NULL,
            CurrentPrimogems      INTEGER NOT NULL,
            CurrentMora           INTEGER NOT NULL,
            LastPrimogems         INTEGER NOT NULL,
            LastMora              INTEGER NOT NULL,
            CurrentPrimogemsLevel INTEGER NOT NULL,
            PrimogemsChangeRate   INTEGER NOT NULL,
            MoraChangeRate        INTEGER NOT NULL,
            PrimogemsGroupBy      TEXT    NOT NULL,
            PRIMARY KEY (Uid, Year, Month)
        );

        CREATE TABLE IF NOT EXISTS TravelersDiaryAwardItem
        (
            Id         INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Uid        INTEGER NOT NULL,
            Year       INTEGER NOT NULL,
            Month      INTEGER NOT NULL,
            Type       INTEGER NOT NULL,
            ActionId   INTEGER NOT NULL,
            ActionName TEXT,
            Time       TEXT    NOT NULL,
            Number     INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_TravelersDiaryAwardItem_Uid_Year_Month ON TravelersDiaryAwardItem (Uid, Year, Month);
        CREATE INDEX IF NOT EXISTS IX_TravelersDiaryAwardItem_Type ON TravelersDiaryAwardItem (Type);
        CREATE INDEX IF NOT EXISTS IX_TravelersDiaryAwardItem_Time ON TravelersDiaryAwardItem (Time);

        CREATE TABLE IF NOT EXISTS ForgottenHallInfo
        (
            Uid        INTEGER NOT NULL,
            ScheduleId INTEGER NOT NULL,
            BeginTime  TEXT    NOT NULL,
            EndTime    TEXT    NOT NULL,
            StarNum    INTEGER NOT NULL,
            MaxFloor   TEXT,
            BattleNum  INTEGER NOT NULL,
            HasData    INTEGER NOT NULL,
            Value      TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_ForgottenHallInfo_ScheduleId ON ForgottenHallInfo (ScheduleId);

        CREATE TABLE IF NOT EXISTS SimulatedUniverseRecord
        (
            Uid           INTEGER NOT NULL,
            ScheduleId    INTEGER NOT NULL,
            FinishCount   INTEGER NOT NULL,
            ScheduleBegin TEXT    NOT NULL,
            ScheduleEnd   TEXT    NOT NULL,
            HasData       INTEGER NOT NULL,
            Value         TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_SimulatedUniverseRecord_ScheduleId ON SimulatedUniverseRecord (ScheduleId);

        CREATE TABLE IF NOT EXISTS TrailblazeCalendarMonthData
        (
            Uid              INTEGER NOT NULL,
            Month            TEXT    NOT NULL,
            CurrentHcoin     INTEGER NOT NULL,
            CurrentRailsPass INTEGER NOT NULL,
            LastHcoin        INTEGER NOT NULL,
            LastRailsPass    INTEGER NOT NULL,
            HcoinRate        INTEGER NOT NULL,
            RailsRate        INTEGER NOT NULL,
            GroupBy          TEXT    NOT NULL,
            PRIMARY KEY (Uid, Month)
        );

        CREATE TABLE IF NOT EXISTS TrailblazeCalendarDetailItem
        (
            Id         INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Uid        INTEGER NOT NULL,
            Month      TEXT    NOT NULL,
            Type       INTEGER NOT NULL,
            Action     TEXT    NOT NULL,
            ActionName TEXT    NOT NULL,
            Time       TEXT    NOT NULL,
            Number     INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_TrailblazeCalendarDetailItem_Uid_Month ON TrailblazeCalendarDetailItem (Uid, Month);
        CREATE INDEX IF NOT EXISTS IX_TrailblazeCalendarDetailItem_Type ON TrailblazeCalendarDetailItem (Type);
        CREATE INDEX IF NOT EXISTS IX_TrailblazeCalendarDetailItem_Time ON TrailblazeCalendarDetailItem (Time);

        PRAGMA USER_VERSION = 4;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v5 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GenshinGachaInfo
        (
            Id          INTEGER NOT NULL PRIMARY KEY,
            Name        TEXT,
            Icon        TEXT,
            Element     INTEGER NOT NULL,
            Level       INTEGER NOT NULL,
            CatId       INTEGER NOT NULL,
            WeaponCatId INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaInfo_Name ON GenshinGachaInfo (Name);

        CREATE TABLE IF NOT EXISTS StarRailGachaInfo
        (
            ItemId         INTEGER NOT NULL PRIMARY KEY,
            ItemName       TEXT,
            IconUrl        TEXT,
            DamageType     INTEGER NOT NULL,
            Rarity         INTEGER NOT NULL,
            AvatarBaseType INTEGER NOT NULL,
            WikiUrl        TEXT,
            IsSystem       INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaInfo_Name ON StarRailGachaInfo (ItemName);

        PRAGMA USER_VERSION = 5;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v6 = """
        BEGIN TRANSACTION;

        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_Name ON GenshinGachaItem (Name);
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_ItemId ON GenshinGachaItem (ItemId);
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_Name ON StarRailGachaItem (Name);
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_ItemId ON StarRailGachaItem (ItemId);

        PRAGMA USER_VERSION = 6;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v7 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GenshinQueryItem
        (
            Uid      INTEGER NOT NULL,
            Id       INTEGER NOT NULL,
            AddNum   INTEGER NOT NULL,
            Reason   TEXT,
            DateTime TEXT,
            Type     INTEGER NOT NULL,
            Icon     TEXT,
            Level    INTEGER NOT NULL,
            Quality  INTEGER NOT NULL,
            Name     TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_Id ON GenshinQueryItem (Id);
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_AddNum ON GenshinQueryItem (AddNum);
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_Reason ON GenshinQueryItem (Reason);
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_DateTime ON GenshinQueryItem (DateTime);
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_Type ON GenshinQueryItem (Type);

        CREATE TABLE IF NOT EXISTS StarRailQueryItem
        (
            Id              INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Uid             INTEGER NOT NULL,
            Type            INTEGER NOT NULL,
            Action          TEXT,
            AddNum          INTEGER NOT NULL,
            Time            TEXT,
            RelicName       TEXT,
            RelicLevel      INTEGER NOT NULL,
            RelicRarity     INTEGER NOT NULL,
            EquipmentName   TEXT,
            EquipmentLevel  INTEGER NOT NULL,
            EquipmentRarity INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_Uid ON StarRailQueryItem (Uid);
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_Type ON StarRailQueryItem (Type);
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_Action ON StarRailQueryItem (Action);
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_AddNum ON StarRailQueryItem (AddNum);
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_Time ON StarRailQueryItem (Time);

        PRAGMA USER_VERSION = 7;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v8 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS PureFictionInfo
        (
            Uid        INTEGER NOT NULL,
            ScheduleId INTEGER NOT NULL,
            BeginTime  TEXT    NOT NULL,
            EndTime    TEXT    NOT NULL,
            StarNum    INTEGER NOT NULL,
            MaxFloor   TEXT,
            BattleNum  INTEGER NOT NULL,
            HasData    INTEGER NOT NULL,
            Value      TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_PureFictionInfo_ScheduleId ON PureFictionInfo (ScheduleId);

        PRAGMA USER_VERSION = 8;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v9 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS ZZZGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_ZZZGachaItem_Id ON ZZZGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_ZZZGachaItem_RankType ON ZZZGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_ZZZGachaItem_GachaType ON ZZZGachaItem (GachaType);

        CREATE TABLE IF NOT EXISTS ApocalypticShadowInfo
        (
            Uid           INTEGER NOT NULL,
            ScheduleId    INTEGER NOT NULL,
            BeginTime     TEXT    NOT NULL,
            EndTime       TEXT    NOT NULL,
            UpperBossIcon TEXT    NOT NULL,
            LowerBossIcon TEXT    NOT NULL,
            StarNum       INTEGER NOT NULL,
            MaxFloor      TEXT,
            BattleNum     INTEGER NOT NULL,
            HasData       INTEGER NOT NULL,
            Value         TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_ApocalypticShadowInfo_ScheduleId ON ApocalypticShadowInfo (ScheduleId);

        PRAGMA USER_VERSION = 9;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v10 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS ZZZQueryItem
        (
            Id           INTEGER NOT NULL,
            Uid          INTEGER NOT NULL,
            Type         INTEGER NOT NULL,
            Reason       TEXT,
            AddNum       INTEGER NOT NULL,
            DateTime     TEXT,
            EquipName    TEXT,
            EquipRarity  INTEGER NOT NULL,
            EquipLevel   INTEGER NOT NULL,
            WeaponName   TEXT,
            WeaponRarity INTEGER NOT NULL,
            WeaponLevel  INTEGER NOT NULL,
            ClientIp     TEXT,
            ActionName   TEXT,
            CardType     INTEGER NOT NULL,
            ItemName     TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_Id ON ZZZQueryItem (Id);
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_Type ON ZZZQueryItem (Type);
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_Reason ON ZZZQueryItem (Reason);
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_AddNum ON ZZZQueryItem (AddNum);
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_DateTime ON ZZZQueryItem (DateTime);

        CREATE TABLE IF NOT EXISTS ImaginariumTheaterInfo
        (
            Uid          INTEGER NOT NULL,
            ScheduleId   INTEGER NOT NULL,
            StartTime    TEXT,
            EndTime      TEXT,
            DifficultyId INTEGER NOT NULL,
            MaxRoundId   INTEGER NOT NULL,
            Heraldry     INTEGER NOT NULL,
            MedalNum     INTEGER NOT NULL,
            Value        TEXT,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_ImaginariumTheaterInfo_ScheduleId ON ImaginariumTheaterInfo (ScheduleId);

        PRAGMA USER_VERSION = 10;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v11 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS InterKnotReportSummary
        (
            Uid       INTEGER NOT NULL,
            DataMonth TEXT    NOT NULL,
            Value     TEXT,
            PRIMARY KEY (Uid, DataMonth)
        );

        CREATE TABLE IF NOT EXISTS InterKnotReportDetailItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            DataMonth TEXT    NOT NULL,
            DataType  TEXT    NOT NULL,
            Action    TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            Number       INTEGER NOT NULL,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_InterKnotReportDetailItem_DataMonth ON InterKnotReportDetailItem (DataMonth);
        CREATE INDEX IF NOT EXISTS IX_InterKnotReportDetailItem_DataType ON InterKnotReportDetailItem (DataType);
        CREATE INDEX IF NOT EXISTS IX_InterKnotReportDetailItem_Time ON InterKnotReportDetailItem (Time);

        PRAGMA USER_VERSION = 11;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v12 = """
        BEGIN TRANSACTION;

        UPDATE PlayTimeItem SET GameBiz = 'hk4e_cn' WHERE GameBiz IN (11, 13);
        UPDATE PlayTimeItem SET GameBiz = 'hk4e_global' WHERE GameBiz = 12;
        UPDATE PlayTimeItem SET GameBiz = 'hk4e_bilibili' WHERE GameBiz = 14;
        UPDATE PlayTimeItem SET GameBiz = 'hkrpg_cn' WHERE GameBiz = 21;
        UPDATE PlayTimeItem SET GameBiz = 'hkrpg_global' WHERE GameBiz = 22;
        UPDATE PlayTimeItem SET GameBiz = 'hkrpg_bilibili' WHERE GameBiz = 24;
        UPDATE PlayTimeItem SET GameBiz = 'bh3_cn' WHERE GameBiz = 31;
        UPDATE PlayTimeItem SET GameBiz = 'bh3_global' WHERE GameBiz IN (32, 33, 34, 35, 36);
        UPDATE PlayTimeItem SET GameBiz = 'nap_cn' WHERE GameBiz = 41;
        UPDATE PlayTimeItem SET GameBiz = 'nap_global' WHERE GameBiz = 42;
        UPDATE PlayTimeItem SET GameBiz = 'nap_bilibili' WHERE GameBiz = 44;

        CREATE TABLE IF NOT EXISTS PlayTimeItem_dg_tmp
        (
            TimeStamp INTEGER PRIMARY KEY,
            GameBiz   TEXT    NOT NULL,
            Pid       INTEGER NOT NULL,
            State     INTEGER NOT NULL,
            CursorPos INTEGER NOT NULL,
            Message   TEXT
        );
        INSERT INTO PlayTimeItem_dg_tmp(TimeStamp, GameBiz, Pid, State, CursorPos, Message) SELECT TimeStamp, GameBiz, Pid, State, CursorPos, Message FROM PlayTimeItem;
        DROP TABLE IF EXISTS PlayTimeItem;
        ALTER TABLE PlayTimeItem_dg_tmp RENAME TO PlayTimeItem;
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_GameBiz ON PlayTimeItem(GameBiz);
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_Pid ON PlayTimeItem(Pid);
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_State ON PlayTimeItem(State);

        DROP TABLE IF EXISTS GachaLogUrl;
        CREATE TABLE IF NOT EXISTS GachaLogUrl
        (
            GameBiz TEXT    NOT NULL,
            Uid     INTEGER NOT NULL,
            Url     TEXT    NOT NULL,
            Time    TEXT    NOT NULL,
            PRIMARY KEY (GameBiz, Uid)
        );

        ALTER TABLE GameRecordRole ADD COLUMN HeadIcon TEXT;

        PRAGMA USER_VERSION = 12;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v13 = """
        BEGIN TRANSACTION;

        DROP TABLE IF EXISTS GameAccount;
        CREATE TABLE IF NOT EXISTS GameAccount
        (
            SHA256  TEXT    NOT NULL,
            GameBiz INTEGER NOT NULL,
            Uid     TEXT    NOT NULL,
            Name    TEXT    NOT NULL,
            Value   BLOB    NOT NULL,
            Time    TEXT    NOT NULL,
            PRIMARY KEY (SHA256, GameBiz)
        );
        CREATE INDEX IF NOT EXISTS IX_GameAccount_GameBiz ON GameAccount (GameBiz);

        CREATE TABLE IF NOT EXISTS ZZZGachaInfo
        (
            Id          INTEGER NOT NULL PRIMARY KEY,
            Name        TEXT,
            Icon        TEXT,
            Rarity      INTEGER NOT NULL,
            ElementType INTEGER NOT NULL,
            Profession  INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_ZZZGachaInfo_Name ON ZZZGachaInfo (Name);

        PRAGMA USER_VERSION = 13;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v14 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS ShiyuDefenseInfo
        (
            Uid            INTEGER NOT NULL,
            ScheduleId     INTEGER NOT NULL,
            BeginTime      TEXT    NOT NULL,
            EndTime        TEXT    NOT NULL,
            HasData        INTEGER NOT NULL,
            MaxRating      Text,
            MaxRatingTimes INTEGER NOT NULL,
            MaxLayer       INTEGER NOT NULL,
            Value          TEXT,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_ShiyuDefenseInfo_ScheduleId ON ShiyuDefenseInfo (ScheduleId);

        CREATE TABLE IF NOT EXISTS DeadlyAssaultInfo
        (
            Uid            INTEGER NOT NULL,
            ZoneId         INTEGER NOT NULL,
            StartTime      TEXT    NOT NULL,
            EndTime        TEXT    NOT NULL,
            HasData        INTEGER NOT NULL,
            RankPercent    INTEGER NOT NULL,
            TotalScore     INTEGER NOT NULL,
            TotalStar      INTEGER NOT NULL,
            Value          TEXT,
            PRIMARY KEY (Uid, ZoneId)
        );
        CREATE INDEX IF NOT EXISTS IX_DeadlyAssaultInfo_ZoneId ON DeadlyAssaultInfo (ZoneId);

        PRAGMA USER_VERSION = 14;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v15 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS StygianOnslaughtInfo
        (
            Uid           INTEGER NOT NULL,
            ScheduleId    INTEGER NOT NULL,
            StartDateTime TEXT    NOT NULL,
            EndDateTime   TEXT    NOT NULL,
            Difficulty    INTEGER NOT NULL,
            Second        INTEGER NOT NULL,
            Value         TEXT,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_StygianOnslaughtInfo_ScheduleId ON StygianOnslaughtInfo (ScheduleId);

        PRAGMA USER_VERSION = 15;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v16 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GenshinBeyondGachaItem
        (
            Uid         INTEGER,
            Id          INTEGER,
            Region      TEXT,
            OpGachaType INTEGER,
            ScheduleId  INTEGER,
            ItemType    TEXT,
            ItemId      INTEGER,
            ItemName    TEXT,
            RankType    INTEGER,
            IsUp        INTEGER,
            Time        TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinBeyondGachaItem_Id ON GenshinBeyondGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_GenshinBeyondGachaItem_OpGachaType ON GenshinBeyondGachaItem (OpGachaType);

        ALTER TABLE ImaginariumTheaterInfo RENAME TO GenshinImaginariumTheaterInfo;
        ALTER TABLE SpiralAbyssInfo RENAME TO GenshinSpiralAbyssInfo;
        ALTER TABLE StygianOnslaughtInfo RENAME TO GenshinStygianOnslaughtInfo;
        ALTER TABLE TravelersDiaryAwardItem RENAME TO GenshinTravelersDiaryAwardItem;
        ALTER TABLE TravelersDiaryMonthData RENAME TO GenshinTravelersDiaryMonthData;

        ALTER TABLE ApocalypticShadowInfo RENAME TO StarRailApocalypticShadowInfo;
        ALTER TABLE ForgottenHallInfo RENAME TO StarRailForgottenHallInfo;
        ALTER TABLE PureFictionInfo RENAME TO StarRailPureFictionInfo;
        ALTER TABLE SimulatedUniverseRecord RENAME TO StarRailSimulatedUniverseRecord;
        ALTER TABLE TrailblazeCalendarMonthData RENAME TO StarRailTrailblazeCalendarMonthData;
        ALTER TABLE TrailblazeCalendarDetailItem RENAME TO StarRailTrailblazeCalendarDetailItem;

        ALTER TABLE DeadlyAssaultInfo RENAME TO ZZZDeadlyAssaultInfo;
        ALTER TABLE InterKnotReportSummary RENAME TO ZZZInterKnotReportSummary;
        ALTER TABLE InterKnotReportDetailItem RENAME TO ZZZInterKnotReportDetailItem;
        ALTER TABLE ShiyuDefenseInfo RENAME TO ZZZShiyuDefenseInfo;

        PRAGMA USER_VERSION = 16;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v17 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GenshinBeyondGachaInfo
        (
            Id   INTEGER PRIMARY KEY,
            Name TEXT,
            Rank INTEGER NOT NULL,
            Icon TEXT
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinBeyondGachaInfo_Name ON GenshinBeyondGachaInfo (Name);

        PRAGMA USER_VERSION = 17;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v18 = """
        BEGIN TRANSACTION;

        CREATE TABLE GenshinQueryItem_dg_tmp
        (
            Uid      INTEGER NOT NULL,
            Id       INTEGER NOT NULL,
            AddNum   INTEGER NOT NULL,
            Reason   TEXT,
            DateTime TEXT,
            Type     INTEGER NOT NULL,
            Icon     TEXT,
            Level    INTEGER NOT NULL,
            Quality  INTEGER NOT NULL,
            Name     TEXT,
            PRIMARY KEY (Uid, Id, Type)
        );
        INSERT INTO GenshinQueryItem_dg_tmp(Uid, Id, AddNum, Reason, DateTime, Type, Icon, Level, Quality, Name)
        SELECT Uid, Id, AddNum, Reason, DateTime, Type, Icon, Level, Quality, Name FROM GenshinQueryItem;
        DROP TABLE GenshinQueryItem;
        ALTER TABLE GenshinQueryItem_dg_tmp RENAME TO GenshinQueryItem;
        CREATE INDEX IX_GenshinQueryItem_AddNum ON GenshinQueryItem (AddNum);
        CREATE INDEX IX_GenshinQueryItem_DateTime ON GenshinQueryItem (DateTime);
        CREATE INDEX IX_GenshinQueryItem_Id ON GenshinQueryItem (Id);
        CREATE INDEX IX_GenshinQueryItem_Reason ON GenshinQueryItem (Reason);
        CREATE INDEX IX_GenshinQueryItem_Type ON GenshinQueryItem (Type);

        CREATE TABLE ZZZShiyuDefenseInfo_dg_tmp
        (
            Uid            INTEGER           NOT NULL,
            ScheduleId     INTEGER           NOT NULL,
            BeginTime      TEXT              NOT NULL,
            EndTime        INTEGER           NOT NULL,
            Version        TEXT,
            HasData        INTEGER           NOT NULL,
            MaxRating      TEXT,
            MaxRatingTimes INTEGER DEFAULT 0 NOT NULL,
            MaxLayer       INTEGER DEFAULT 0 NOT NULL,
            V2Score        INTEGER DEFAULT 0 NOT NULL,
            Value          TEXT,
            PRIMARY KEY (Uid, ScheduleId)
        );
        INSERT INTO ZZZShiyuDefenseInfo_dg_tmp(Uid, ScheduleId, BeginTime, EndTime, Version, HasData, MaxRating, MaxRatingTimes, MaxLayer, Value)
        SELECT Uid, ScheduleId, BeginTime, EndTime, 'v1', HasData, MaxRating, MaxRatingTimes, MaxLayer, Value FROM ZZZShiyuDefenseInfo;
        DROP TABLE ZZZShiyuDefenseInfo;
        ALTER TABLE ZZZShiyuDefenseInfo_dg_tmp RENAME TO ZZZShiyuDefenseInfo;

        CREATE TABLE IF NOT EXISTS StarRailChallengePeakData
        (
            Uid         INTEGER NOT NULL,
            GroupId     INTEGER NOT NULL,
            GameVersion TEXT    NOT NULL,
            BossStars   INTEGER NOT NULL DEFAULT 0,
            MobStars    INTEGER NOT NULL DEFAULT 0,
            BossIcon    TEXT,
            Value       TEXT,
            PRIMARY KEY (Uid, GroupId)
        );

        PRAGMA USER_VERSION = 18;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v19 = """
        BEGIN TRANSACTION;

        ALTER TABLE StarRailApocalypticShadowInfo ADD COLUMN ExtraStarNum INTEGER DEFAULT 0 NOT NULL;
        ALTER TABLE StarRailApocalypticShadowInfo ADD COLUMN TierceBossIcon TEXT;
        ALTER TABLE StarRailPureFictionInfo ADD COLUMN ExtraStarNum INTEGER DEFAULT 0 NOT NULL;
        ALTER TABLE StarRailForgottenHallInfo ADD COLUMN ExtraStarNum INTEGER DEFAULT 0 NOT NULL;

        PRAGMA USER_VERSION = 19;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v20 = """
        BEGIN TRANSACTION;

        ALTER TABLE ZZZDeadlyAssaultInfo ADD COLUMN HasHard INTEGER DEFAULT 0 NOT NULL;
        ALTER TABLE ZZZDeadlyAssaultInfo ADD COLUMN HardTotalScore INTEGER DEFAULT 0 NOT NULL;
        ALTER TABLE ZZZDeadlyAssaultInfo ADD COLUMN HardTotalStar INTEGER DEFAULT 0 NOT NULL;

        PRAGMA USER_VERSION = 20;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v21 = """
        BEGIN TRANSACTION;

        UPDATE PlayTimeItem SET GameBiz = REPLACE(GameBiz, '_bilibili', '_cn') WHERE GameBiz LIKE '%_bilibili';

        CREATE TABLE IF NOT EXISTS PlayTimeStats
        (
            Id           INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            GameBiz      TEXT    NOT NULL,
            Pid          INTEGER NOT NULL,
            StartTime    INTEGER NOT NULL,
            EndTime      INTEGER NOT NULL,
            Interruption INTEGER NOT NULL DEFAULT 0,
            Type         INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_PlayTimeStats_GameBiz_StartTime_Pid ON PlayTimeStats (GameBiz, StartTime, Pid);
        PRAGMA USER_VERSION = 21;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 鸣潮与终末地的抽卡记录。
    /// 结构与米哈游的记录表一致，只是新增两张表，不动既有数据。
    /// <para/>
    /// 这两张表本来是 v21，与上游 0.18.2 的 v21 撞号后让给了上游，改成 v22。
    /// 在本分支上跑过旧 v21 的数据库版本号已经是 21，再升级只会执行 v22，
    /// 会漏掉上游 v21 建的 PlayTimeStats，因此这里把它一并补上。
    /// 两段都是幂等的，正常升级路径重复执行也没有副作用。
    /// </summary>
    private const string Sql_v22 = """
        BEGIN TRANSACTION;

        UPDATE PlayTimeItem SET GameBiz = REPLACE(GameBiz, '_bilibili', '_cn') WHERE GameBiz LIKE '%_bilibili';

        CREATE TABLE IF NOT EXISTS PlayTimeStats
        (
            Id           INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            GameBiz      TEXT    NOT NULL,
            Pid          INTEGER NOT NULL,
            StartTime    INTEGER NOT NULL,
            EndTime      INTEGER NOT NULL,
            Interruption INTEGER NOT NULL DEFAULT 0,
            Type         INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_PlayTimeStats_GameBiz_StartTime_Pid ON PlayTimeStats (GameBiz, StartTime, Pid);

        CREATE TABLE IF NOT EXISTS WuwaGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_WuwaGachaItem_Id ON WuwaGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_WuwaGachaItem_RankType ON WuwaGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_WuwaGachaItem_GachaType ON WuwaGachaItem (GachaType);

        CREATE TABLE IF NOT EXISTS EndfieldGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_EndfieldGachaItem_Id ON EndfieldGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_EndfieldGachaItem_RankType ON EndfieldGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_EndfieldGachaItem_GachaType ON EndfieldGachaItem (GachaType);

        PRAGMA USER_VERSION = 22;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 异环（斯卡布罗集市）的抽卡记录。
    /// <para/>
    /// 结构与鸣潮、终末地那两张表完全一致：同样没有服务器端记录 ID，
    /// 主键仍是 (Uid, Id)，Id 由 <see cref="Starward.Core.Gacha.GachaSyntheticId"/> 合成，
    /// 重复导入同一份记录只会覆盖同样的行。
    /// </summary>
    private const string Sql_v23 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS NteGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_NteGachaItem_Id ON NteGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_NteGachaItem_RankType ON NteGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_NteGachaItem_GachaType ON NteGachaItem (GachaType);

        PRAGMA USER_VERSION = 23;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 异环记录多存一个 <c>ResultType</c>。
    /// <para/>
    /// 斯卡布罗集市是个棋盘：掷一次骰子才是一抽，而角色几乎都是积分给的
    /// （<c>points_gift</c>），与那次投掷共用时间戳。只存稀有度分不出这两者，
    /// 抽数与保底就会算错，因此把导出文件里的 <c>result_type</c> 一并存下来。
    /// <para/>
    /// 同时存下 <c>reward_id</c> 原文：ItemId 是散列过的整数，查不回中文名。
    /// </summary>
    private const string Sql_v24 = """
        BEGIN TRANSACTION;

        ALTER TABLE NteGachaItem ADD COLUMN ResultType TEXT;
        ALTER TABLE NteGachaItem ADD COLUMN RewardId TEXT;

        PRAGMA USER_VERSION = 24;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 清掉终末地那些没有物品的记录。
    /// <para/>
    /// 寻访接口偶尔会在一次十连的十条之外多给一条 charId、charName、rarity
    /// 全空的记录，它是累计 60 抽福利赠送的那张十连券（游戏内显示为「寻访情报书」）
    /// 而不是一抽，留着只会让卡池总数与「已垫」多算。
    /// <see cref="Starward.Core.Gacha.Gryphline.GryphlineGachaClient"/>
    /// 现在已经在解析时跳过，这里把先前存进来的删掉。
    /// </summary>
    private const string Sql_v25 = """
        BEGIN TRANSACTION;

        DELETE FROM EndfieldGachaItem WHERE RankType = 0 AND (Name IS NULL OR Name = '') AND ItemId = 0;

        PRAGMA USER_VERSION = 25;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 终末地记录多存 <c>PoolId</c> 与 <c>IsFree</c>。
    /// <para/>
    /// 限定池有两档累计福利，都是赠送一次十连：累计 30 抽送的那次用在本期，
    /// 不计入任何保底计数；累计 60 抽送的那次要下一期才能用，计入下一期的保底。
    /// 两者都带 <c>isFree</c>，只能靠属于哪一期来分，因此两列都要存。
    /// <para/>
    /// 旧记录这两列为空，墊抽算法暂时还没用到它们，行为与从前一致；
    /// 重新获取一次记录就会补上。
    /// </summary>
    private const string Sql_v26 = """
        BEGIN TRANSACTION;

        ALTER TABLE EndfieldGachaItem ADD COLUMN PoolId TEXT;
        ALTER TABLE EndfieldGachaItem ADD COLUMN IsFree INTEGER NOT NULL DEFAULT 0;

        PRAGMA USER_VERSION = 26;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 终末地的干员与武器图示。
    /// <para/>
    /// 以记录里的 ItemId（散列后的整数）为主键，读取时直接对上；
    /// <c>Key</c> 留着原始的 charId / weaponId，散列不可逆，以后要用只能从这里找。
    /// </summary>
    private const string Sql_v27 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS EndfieldGachaInfo
        (
            ItemId INTEGER NOT NULL PRIMARY KEY,
            Key    TEXT    NOT NULL,
            Icon   TEXT    NOT NULL
        );

        PRAGMA USER_VERSION = 27;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 鸣潮与异环的物品图示，结构与 <c>EndfieldGachaInfo</c> 相同。
    /// <para/>
    /// 鸣潮的 ItemId 就是 resourceId；异环的是 reward_id 散列后的整数，
    /// 原字符串在记录的 RewardId 里也有一份。
    /// </summary>
    private const string Sql_v28 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS WuwaGachaInfo
        (
            ItemId INTEGER NOT NULL PRIMARY KEY,
            Key    TEXT    NOT NULL,
            Icon   TEXT    NOT NULL
        );

        CREATE TABLE IF NOT EXISTS NteGachaInfo
        (
            ItemId INTEGER NOT NULL PRIMARY KEY,
            Key    TEXT    NOT NULL,
            Icon   TEXT    NOT NULL
        );

        PRAGMA USER_VERSION = 28;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 异环物品另存稀有度与英文名，给 nte-exporter 对照表跟不上的新物品兜底。
    /// 清空旧表，让下次打开抽卡页时按新结构重取一次。
    /// </summary>
    private const string Sql_v29 = """
        BEGIN TRANSACTION;

        ALTER TABLE NteGachaInfo ADD COLUMN RankType INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE NteGachaInfo ADD COLUMN Name TEXT;
        DELETE FROM NteGachaInfo;

        PRAGMA USER_VERSION = 29;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 异环物品另存游戏自己的繁、简中文名。清空旧表，让下次打开抽卡页时重取一次。
    /// </summary>
    private const string Sql_v30 = """
        BEGIN TRANSACTION;

        ALTER TABLE NteGachaInfo ADD COLUMN NameHant TEXT;
        ALTER TABLE NteGachaInfo ADD COLUMN NameHans TEXT;
        DELETE FROM NteGachaInfo;

        PRAGMA USER_VERSION = 30;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 清掉异环记录里同一抽存了两份的情况。
    /// <para/>
    /// ID 的个位往上第 5、6 位是同一秒内的序号：按组内 ordinal 算的落在 99 往下（实际 86 以上），
    /// 撞号退回按位置数的落在 0 往上（实际不超过 13），同一组里两种同时出现，
    /// 就是同一抽被两次导入用两套算法各存了一份。保留条数多的那套，一样多时留按 ordinal 算的，
    /// 与 <c>HottaGachaClient.ReconcileGroups</c> 之后的导入行为一致。
    /// </summary>
    private const string Sql_v31 = """
        BEGIN TRANSACTION;

        CREATE TEMP TABLE NteMixedGroup AS
        SELECT Uid, GachaType, Time,
               SUM((Id / 10000) % 100 < 50)  AS Low,
               SUM((Id / 10000) % 100 >= 50) AS High
        FROM NteGachaItem
        GROUP BY Uid, GachaType, Time
        HAVING Low > 0 AND High > 0;

        DELETE FROM NteGachaItem
        WHERE EXISTS
        (
            SELECT 1 FROM NteMixedGroup g
            WHERE g.Uid = NteGachaItem.Uid AND g.GachaType = NteGachaItem.GachaType AND g.Time = NteGachaItem.Time
              AND ((NteGachaItem.Id / 10000) % 100 < 50) = (g.High >= g.Low)
        );

        DROP TABLE NteMixedGroup;

        PRAGMA USER_VERSION = 31;
        COMMIT TRANSACTION;
        """;


    // 绝区零 HoYoLAB 调频统计工具的 S 级出货（自开服起，只有 S 级），用来补齐本地逐抽记录开始之前的统计。
    // Sort 是该频段自开服起的累计抽数，Count 是这只 S 用了几抽，Time 已换成服务器时区（与逐抽记录一致）；Stats 存各频段的官方总抽数。
    private const string Sql_v32 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS ZZZOfficialGachaS
        (
            Uid       INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            Sort      INTEGER NOT NULL,
            ItemId    INTEGER NOT NULL,
            Name      TEXT,
            ItemType  TEXT,
            Icon      TEXT,
            IsUp      INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Time      TEXT NOT NULL,
            PRIMARY KEY (Uid, GachaType, Sort)
        );

        CREATE TABLE IF NOT EXISTS ZZZOfficialGachaStats
        (
            Uid        INTEGER NOT NULL,
            GachaType  INTEGER NOT NULL,
            TotalCount INTEGER NOT NULL,
            UpdateTime TEXT NOT NULL,
            PRIMARY KEY (Uid, GachaType)
        );

        PRAGMA USER_VERSION = 32;
        COMMIT TRANSACTION;
        """;

    #endregion



}
