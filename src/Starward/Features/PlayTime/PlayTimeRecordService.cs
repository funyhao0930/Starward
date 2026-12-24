using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppLifecycle;
using Starward.Core;
using Starward.Core.Games;
using Starward.Core.Games.HoYo;
using Starward.Core.HoYoPlay;
using Starward.Features.Database;
using Starward.Features.GameLauncher;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Starward.Features.PlayTime;

internal class PlayTimeRecordService
{

    private readonly ILogger<PlayTimeRecordService> _logger;

    private readonly IGameProviderRegistry _providerRegistry;

    private readonly PlayTimeStatsService _playTimeStatsService;


    public PlayTimeRecordService(ILogger<PlayTimeRecordService> logger, IGameProviderRegistry providerRegistry, PlayTimeStatsService playTimeStatsService)
    {
        _logger = logger;
        _providerRegistry = providerRegistry;
        _playTimeStatsService = playTimeStatsService;
    }



    public async Task LogPlayTimeAsync(GameBiz biz, int pid)
    {
        try
        {
            biz = biz.IsBilibili() ? $"{biz.Game}_cn" : biz;
            var instance = AppInstance.FindOrRegisterForKey($"playtime_{pid}");
            if (!instance.IsCurrent)
            {
                _logger.LogWarning("Game process ({biz}, {gamePid}) has been recorded by process ({playtimePid})", biz, pid, instance.ProcessId);
                return;
            }
            _logger.LogInformation("Start to log playtime ({biz}, {pid})", biz, pid);
            var process = Process.GetProcessById(pid);
            // 进程退出后就读不到名称与启动时间了，先记下来
            string processName = process.ProcessName;
            DateTime startTime = process.StartTime;
            string? processPath = TryGetProcessPath(process);
            LogStartState(biz, process);
            var sw = Stopwatch.StartNew();
            long last = 0;
            while (true)
            {
                await Task.Delay(Random.Shared.Next(800, 1200));
                if (process.HasExited)
                {
                    var now = DateTimeOffset.Now;
                    Log(biz, pid, PlayTimeState.Stop, now.ToUnixTimeMilliseconds(), $"{processName} [{now}]");
                    SavePlayTimeStats(biz, pid, startTime, now.DateTime);
                    Process? relaunched = await WaitForRelaunchedProcessAsync(processName, processPath, pid, startTime);
                    if (relaunched is null)
                    {
                        break;
                    }
                    // 本进程改为记录新的游戏进程，键也要换，否则别处会再开一个进程记录同一段时间
                    AppInstance.GetCurrent().UnregisterKey();
                    instance = AppInstance.FindOrRegisterForKey($"playtime_{relaunched.Id}");
                    if (!instance.IsCurrent)
                    {
                        _logger.LogInformation("Relaunched game process ({biz}, {gamePid}) has been recorded by process ({playtimePid})", biz, relaunched.Id, instance.ProcessId);
                        break;
                    }
                    _logger.LogInformation("Game process relaunched itself, continue to log playtime ({biz}, {oldPid} -> {pid})", biz, pid, relaunched.Id);
                    process = relaunched;
                    pid = relaunched.Id;
                    processName = relaunched.ProcessName;
                    startTime = relaunched.StartTime;
                    processPath = TryGetProcessPath(relaunched) ?? processPath;
                    LogStartState(biz, process);
                    sw.Restart();
                    last = 0;
                    continue;
                }
                else
                {
                    if (sw.ElapsedMilliseconds - last > 30000)
                    {
                        Log(biz, pid, PlayTimeState.Play);
                        last = sw.ElapsedMilliseconds;
                    }
                }
            }
            DatabaseService.SetValue($"playtime_total_{biz}", _playTimeStatsService.GetPlayTimeTotal(biz));
            _logger.LogInformation("End log playtime ({biz}, {pid})", biz, pid);
        }
        catch (Exception ex)
        {
            Log(biz, pid, PlayTimeState.Error, 0, ex.Message);
            _logger.LogError(ex, "Log play time: GameBiz {biz}, Pid {pid}", biz, pid);
        }
    }



    /// <summary>
    /// 游戏进程退出后，等多久看它有没有重新拉起自己
    /// </summary>
    private static readonly TimeSpan RelaunchWaitTime = TimeSpan.FromSeconds(60);


    /// <summary>
    /// 等待退出的游戏进程被同名的新进程接手，找不到返回 null。
    /// <para/>
    /// 白银之城进游戏两三分钟后（下载完热更新）会结束自己、马上拉起新的游戏进程，
    /// 只盯着最初那个进程的话，之后几个小时都没记到（2026-12-16 到 12-18 的日志里每次都是这样）。
    /// 新进程在旧进程退出前后一秒内就出现，这里多留一些余量。
    /// 玩家关掉游戏一分钟内又自己打开，也会接着记，那本来就是在玩。
    /// </summary>
    /// <param name="processName">游戏进程名，不带扩展名</param>
    /// <param name="processPath">刚退出的进程的完整路径，读不到时为 null。
    /// 鸣潮的进程名是很通用的 Client-Win64-Shipping，只比名称的话，一分钟内开的别款同名游戏也会算到它头上，
    /// 因此两边都读得到路径时必须相同；读不到（系统管理员身份的进程）才只比名称。</param>
    /// <param name="exitedPid">刚退出的进程</param>
    /// <param name="exitedStartTime">刚退出的进程的启动时间，只认在它之后启动的进程</param>
    private async Task<Process?> WaitForRelaunchedProcessAsync(string processName, string? processPath, int exitedPid, DateTime exitedStartTime)
    {
        int sessionId = Process.GetCurrentProcess().SessionId;
        var waiting = Stopwatch.StartNew();
        while (waiting.Elapsed < RelaunchWaitTime)
        {
            foreach (Process candidate in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (candidate.Id == exitedPid || candidate.HasExited || candidate.SessionId != sessionId || candidate.StartTime < exitedStartTime)
                    {
                        continue;
                    }
                    if (processPath is not null && TryGetProcessPath(candidate) is string candidatePath
                        && !string.Equals(candidatePath, processPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (App.FindInstanceForKey($"playtime_{candidate.Id}") is not null)
                    {
                        // 已经有别的进程在记录它，例如玩家又从 Starward 启动了一次
                        continue;
                    }
                    return candidate;
                }
                catch (Exception ex)
                {
                    // 读不到启动时间（权限不足）或刚好退出，跳过
                    _logger.LogDebug(ex, "Check relaunched game process ({name}, {pid})", processName, candidate.Id);
                }
            }
            await Task.Delay(1000);
        }
        return null;
    }



    /// <summary>
    /// 进程的完整路径，读不到（权限不足或已退出）返回 null
    /// </summary>
    private static string? TryGetProcessPath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }



    private void LogStartState(GameBiz biz, Process process)
    {
        var startTime = new DateTimeOffset(process.StartTime);
        Log(biz, process.Id, PlayTimeState.Start, startTime.ToUnixTimeMilliseconds(), $"{process.ProcessName} [{startTime}]");
        using var dapper = DatabaseService.CreateConnection();
        var last = dapper.QueryFirstOrDefault<PlayTimeItemStruct>("SELECT * FROM PlayTimeItem WHERE GameBiz = @biz AND Pid = @Id ORDER BY TimeStamp DESC LIMIT 1;", new { biz = biz.ToString(), process.Id });
        DateTimeOffset time = startTime;
        if (last.TimeStamp > startTime.ToUnixTimeMilliseconds())
        {
            time = DateTimeOffset.FromUnixTimeMilliseconds(last.TimeStamp);
        }

        var now = DateTimeOffset.Now;
        if (now - time >= TimeSpan.FromSeconds(60))
        {
            // 补全从开始游戏到开始记录游戏时间之间的记录
            List<PlayTimeItem> list = new List<PlayTimeItem>();
            while (true)
            {
                time = time.AddMilliseconds(Random.Shared.Next(30_000, 32_000));
                if (time < now)
                {
                    list.Add(new PlayTimeItem
                    {
                        TimeStamp = time.ToUnixTimeMilliseconds(),
                        GameBiz = biz,
                        Pid = process.Id,
                        State = PlayTimeState.Play,
                    });
                }
                else
                {
                    break;
                }
            }
            using var t = dapper.BeginTransaction();
            dapper.Execute("INSERT OR REPLACE INTO PlayTimeItem (TimeStamp, GameBiz, Pid, State, CursorPos, Message) VALUES (@TimeStamp, @GameBiz, @Pid, @State, @CursorPos, @Message);", list, t);
            t.Commit();
        }
    }



    private void Log(GameBiz biz, int pid, PlayTimeState state, long ts = 0, string? message = null)
    {
        try
        {
            using var dapper = DatabaseService.CreateConnection();
            var item = new PlayTimeItem
            {
                TimeStamp = ts == 0 ? DateTimeOffset.Now.ToUnixTimeMilliseconds() : ts,
                GameBiz = biz,
                Pid = pid,
                State = state,
                Message = message,
            };
            dapper.Execute("INSERT OR REPLACE INTO PlayTimeItem (TimeStamp, GameBiz, Pid, State, CursorPos, Message) VALUES (@TimeStamp, @GameBiz, @Pid, @State, @CursorPos, @Message);", item);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Log play time: GameBiz {biz}, Pid {pid}, State {state}, Message {message}", biz, pid, state, message);
        }
    }



    private void SavePlayTimeStats(GameBiz biz, int pid, DateTime startTime, DateTime endTime)
    {
        try
        {
            using var dapper = DatabaseService.CreateConnection();
            var stats = new PlayTimeStats
            {
                GameBiz = biz,
                Pid = pid,
                StartTime = new DateTimeOffset(startTime).ToUnixTimeMilliseconds(),
                EndTime = new DateTimeOffset(endTime).ToUnixTimeMilliseconds(),
            };
            using var t = dapper.BeginTransaction();
            dapper.Execute("INSERT OR REPLACE INTO PlayTimeStats (GameBiz, Pid, StartTime, EndTime, Interruption, Type) VALUES (@GameBiz, @Pid, @StartTime, @EndTime, @Interruption, @Type);", stats);
            dapper.Execute("DELETE FROM PlayTimeItem WHERE GameBiz = @GameBiz AND Pid = @Pid AND TimeStamp >= @StartTime AND TimeStamp <= @EndTime;", stats);
            t.Commit();
            _logger.LogInformation("Save play time stats: GameBiz {biz}, Pid {pid}, StartTime {startTime}, EndTime {endTime}, Interruption {interruption}", biz, pid, startTime, endTime, false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save play time stats: GameBiz {biz}, Pid {pid}, StartTime {startTime}, EndTime {endTime}, Interruption {interruption}", biz, pid, startTime, endTime, false);
        }
    }




    #region Start process to log playtime


    /// <summary>
    /// 刚启动的进程与游戏同名时，等它多久没退出才当它就是游戏本体
    /// </summary>
    private static readonly TimeSpan LaunchedProcessGracePeriod = TimeSpan.FromSeconds(10);


    /// <summary>
    /// 官方启动器开着时最多等多久。启动器可能整天挂在后台，不能无限等下去。
    /// </summary>
    private static readonly TimeSpan LauncherWaitLimit = TimeSpan.FromHours(3);


    /// <summary>
    /// 超过 <see cref="GameDescriptor.ProcessStartTimeout"/> 后还要不要继续等：
    /// 官方启动器还开着，就表示玩家可能还在里面更新或校验资源，还没按开始游戏
    /// </summary>
    private static bool IsLauncherKeepingUsWaiting(string? launcherName, TimeSpan elapsed)
    {
        if (string.IsNullOrWhiteSpace(launcherName) || elapsed >= LauncherWaitLimit)
        {
            return false;
        }
        Process[] launchers = Process.GetProcessesByName(launcherName);
        foreach (Process launcher in launchers)
        {
            launcher.Dispose();
        }
        return launchers.Length > 0;
    }



    /// <summary>
    /// 启动进程记录游戏时间，返回游戏进程
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="launched">Starward 刚刚启动的进程。
    /// 有的游戏（蓝色星原）启动的文件一开就退出，再以系统管理员身份拉起同名的进程，
    /// 按名称找会先找到这个马上就退出的进程，游玩时间只记到几秒。
    /// 因此优先找别的同名进程；它等了一阵子还在、又没有别的同名进程，才当它就是游戏本体。</param>
    /// <returns></returns>
    public async Task<Process?> StartProcessToLogAsync(GameKey key, Process? launched = null)
    {
        try
        {
            GameBiz biz = new(GameKeyResolver.ToSettingsKey(key));
            string name = await GetGameExeNameWithoutExtensionAsync(key);
            // 经过登录外壳的游戏，进程可能几分钟后才出现，等待时间由游戏自己决定
            GameDescriptor? descriptor = _providerRegistry.GetGame(key);
            TimeSpan timeout = descriptor?.ProcessStartTimeout ?? TimeSpan.FromSeconds(30);
            string? launcherName = descriptor?.LauncherProcessName;
            var waiting = Stopwatch.StartNew();
            while (waiting.Elapsed < timeout || IsLauncherKeepingUsWaiting(launcherName, waiting.Elapsed))
            {
                await Task.Delay(2000);
                var processes = Process.GetProcessesByName(name);
                if (processes.Length == 0)
                {
                    continue;
                }
                if (launched is not null && processes.Any(x => x.Id == launched.Id))
                {
                    if (processes.Length == 1 && waiting.Elapsed < LaunchedProcessGracePeriod)
                    {
                        // 只有刚启动的那个，可能是正要退出的中转进程，再等一下
                        continue;
                    }
                    if (processes.Length > 1)
                    {
                        processes = processes.Where(x => x.Id != launched.Id).ToArray();
                    }
                }
                foreach (var process in processes)
                {
                    var instance = App.FindInstanceForKey($"playtime_{process.Id}");
                    if (instance != null)
                    {
                        // 已经有进程在记录该游戏
                        _logger.LogInformation("Game process ({biz}, {gamePid}) has been recorded by process ({playtimePid})", biz, process.Id, instance.ProcessId);
                        return process;
                    }
                    if (process.SessionId != Process.GetCurrentProcess().SessionId)
                    {
                        // 游戏进程不在当前会话
                        _logger.LogWarning("Game process ({biz}, {gamePid}) is not in the current session", biz, process.Id);
                        continue;
                    }
                    _logger.LogInformation("Start to log playtime ({biz}, {pid})", biz, process.Id);
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = AppConfig.StarwardExecutePath,
                        Arguments = $"playtime --biz {biz} --pid {process.Id}",
                        CreateNoWindow = true,
                    });
                    return process;
                }
            }
            // 以前这里是静默返回，游玩时间不记录时完全看不出原因
            _logger.LogWarning("Game process ({biz}, {name}) did not appear within {elapsed}, play time is not recorded.",
                               biz, name, waiting.Elapsed);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start process to log play time");
        }
        return null;
    }


    /// <summary>
    /// 启动进程记录游戏时间
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="pid"></param>
    /// <returns></returns>
    public async Task StartProcessToLogAsync(GameKey key, int pid)
    {
        try
        {
            Process process = Process.GetProcessById(pid);
            GameBiz biz = new(GameKeyResolver.ToSettingsKey(key));
            string name = await GetGameExeNameWithoutExtensionAsync(key);
            if (process.ProcessName != name)
            {
                _logger.LogWarning("Game process ({biz}, {gamePid}) is not the expected process ({name})", biz, pid, process.ProcessName);
                return;
            }
            var instance = App.FindInstanceForKey($"playtime_{pid}");
            if (instance != null)
            {
                _logger.LogWarning("Game process ({biz}, {gamePid}) has been recorded by process ({playtimePid})", biz, pid, instance.ProcessId);
                return;
            }

            Process? p = Process.Start(new ProcessStartInfo
            {
                FileName = AppConfig.StarwardExecutePath,
                Arguments = $"playtime --biz {biz} --pid {process.Id}",
                CreateNoWindow = true,
            });
            _logger.LogInformation("Start process to log play time: GameBiz {biz}, Pid {pid}, ProcessId {processId}", biz, pid, p?.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start process to log play time: GameBiz {biz}, Pid {pid}", GameKeyResolver.ToSettingsKey(key), pid);
        }
    }




    /// <summary>
    /// 游戏进程名，不带 .exe 扩展名
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public async Task<string> GetGameExeNameWithoutExtensionAsync(GameKey key)
    {
        // 部分游戏启动的是一层外壳，记录游玩时间要找的是真正的游戏进程
        if (_providerRegistry.GetGame(key)?.ProcessNameWithoutExtension is string processName)
        {
            return processName;
        }
        string? name = await _providerRegistry.GetRequiredLaunchProvider(key).GetExecutableNameAsync(key);
        return name?.Replace(".exe", "") ?? throw new ArgumentOutOfRangeException(nameof(key), key.ToString(), "Unknown game.");
    }



    #endregion



}
