using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Starward.Core;
using Starward.Core.Gacha.Genshin;
using Starward.Core.Gacha.Gryphline;
using Starward.Core.Gacha.Hotta;
using Starward.Core.Gacha.Kuro;
using Starward.Core.Gacha.StarRail;
using Starward.Core.Gacha.ZZZ;
using Starward.Core.GameNotice;
using Starward.Core.GameRecord;
using Starward.Core.Games;
using Starward.Core.Games.Gryphline;
using Starward.Core.Games.HappyElements;
using Starward.Core.Games.HoYo;
using Starward.Core.Games.Hotta;
using Starward.Core.Games.Kuro;
using Starward.Core.Games.Manjuu;
using Starward.Core.HoYoPlay;
using Starward.Core.Launcher.Gryphline;
using Starward.Core.Launcher.Hotta;
using Starward.Core.Launcher.Kuro;
using Starward.Core.SelfQuery;
using Starward.Features.Background;
using Starward.Features.Database;
using Starward.Features.Gacha;
using Starward.Features.Gacha.UIGF;
using Starward.Features.GameAccount;
using Starward.Features.GameInstall;
using Starward.Features.GameLauncher;
using Starward.Features.GameRecord;
using Starward.Features.GameSetting;
using Starward.Features.HoYoPlay;
using Starward.Features.PlayTime;
using Starward.Features.RPC;
using Starward.Features.Screenshot;
using Starward.Features.SelfQuery;
using Starward.Features.Update;
using Starward.Providers;
using Starward.Providers.Gryphline;
using Starward.Providers.HappyElements;
using Starward.Providers.HoYo;
using Starward.Providers.Hotta;
using Starward.Providers.Kuro;
using Starward.Providers.Manjuu;
using Starward.Setup.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;

namespace Starward;

public static partial class AppConfig
{

    private static IServiceProvider _serviceProvider;


    private static void BuildServiceProvider()
    {
        if (_serviceProvider == null)
        {
            var logFolder = Path.Combine(CacheFolder, "log");
            Directory.CreateDirectory(logFolder);
            LogFile = Path.Combine(logFolder, $"Starward_{DateTime.Now:yyMMdd}.log");
            Log.Logger = new LoggerConfiguration().WriteTo.File(path: LogFile, shared: true, outputTemplate: $$"""[{Timestamp:HH:mm:ss.fff}] [{Level:u4}] [{{Path.GetFileName(Environment.ProcessPath)}} ({{Environment.ProcessId}})] {SourceContext}{NewLine}{Message}{NewLine}{Exception}{NewLine}""")
                                                  .Enrich.FromLogContext()
                                                  .CreateLogger();
            Log.Information($"Welcome to Starward v{AppVersion}\r\nSystem: {Environment.OSVersion}\r\nCommand Line: {Environment.CommandLine}");

            var sc = new ServiceCollection();
            sc.AddMemoryCache();
            sc.AddLogging(c => c.AddSerilog(Log.Logger));
            sc.AddHttpClient().ConfigureHttpClientDefaults(ConfigDefaultHttpClient);

            sc.AddSingleton<HoYoPlayClient>();
            sc.AddSingleton<GameNoticeClient>();
            sc.AddSingleton<HoYoPlayService>();

            // 多游戏 Provider 架构
            sc.AddSingleton<IGameProviderRegistry, GameProviderRegistry>();
            sc.AddSingleton<IGameLaunchSettings, AppConfigGameLaunchSettings>();
            sc.AddSingleton<IHoYoGameInfoSource, HoYoGameInfoSource>();
            sc.AddSingleton<IHoYoLaunchHooks, HoYoLaunchHooks>();
            sc.AddSingleton<IGameCatalogProvider, HoYoCatalogProvider>();
            sc.AddSingleton<IGameDiscoveryProvider, HoYoDiscoveryProvider>();
            sc.AddSingleton<IGameLaunchProvider, HoYoLaunchProvider>();

            // 仅支持启动的游戏，目录是固定的，启动流程也没有特殊之处，
            // 因此复用通用的 Simple 实现，不必各自写一套。
            // 鸣潮只多一个要看本机装了哪几档资源才能决定的参数（-krqlv），启动 Provider 另有子类。
            AddSimpleGameProvider(sc, KuroGameMapping.ProviderId, KuroGameMapping.GetDescriptors, (catalog, settings) => new KuroGameLaunchProvider(catalog, settings));
            sc.AddSingleton<IGameDiscoveryProvider, KuroDiscoveryProvider>();

            AddSimpleGameProvider(sc, HottaGameMapping.ProviderId, HottaGameMapping.GetDescriptors);
            sc.AddSingleton<IGameDiscoveryProvider, HottaDiscoveryProvider>();

            AddSimpleGameProvider(sc, GryphlineGameMapping.ProviderId, GryphlineGameMapping.GetDescriptors, (catalog, settings) => new GryphlineGameLaunchProvider(catalog, settings));
            sc.AddSingleton<IGameDiscoveryProvider, GryphlineDiscoveryProvider>();

            // 蓝色星原：AzurPromilia.exe 会以系统管理员身份重新拉起自己，启动 Provider 改按进程名追踪
            AddSimpleGameProvider(sc, ManjuuGameMapping.ProviderId, ManjuuGameMapping.GetDescriptors, (catalog, settings) => new ManjuuGameLaunchProvider(catalog, settings));
            sc.AddSingleton<IGameDiscoveryProvider, ManjuuDiscoveryProvider>();

            // 白银之城：游戏要官方启动器发的一次性 -Key，只能打开官方启动器，再按 Shipping 进程名追踪
            AddSimpleGameProvider(sc, HappyElementsGameMapping.ProviderId, HappyElementsGameMapping.GetDescriptors,
                (catalog, settings) => new HappyElementsGameLaunchProvider(catalog, settings, HappyElementsDiscoveryProvider.GetLauncherExecutablePath));
            sc.AddSingleton<IGameDiscoveryProvider, HappyElementsDiscoveryProvider>();

            // 在线背景图。各家官方启动器的接口形状差别很大，
            // 由各自的 Provider 换成统一的 GameBackground。
            sc.AddSingleton<BackgroundProviderRegistry>();
            sc.AddSingleton<IGameBackgroundProvider, HoYoBackgroundProvider>();
            sc.AddSingleton<KuroLauncherClient>();
            sc.AddSingleton<IGameBackgroundProvider, KuroBackgroundProvider>();
            sc.AddSingleton<GryphlineLauncherClient>();
            sc.AddSingleton<IGameBackgroundProvider, GryphlineBackgroundProvider>();
            sc.AddSingleton<HottaLauncherClient>();
            sc.AddSingleton<IGameBackgroundProvider, HottaBackgroundProvider>();
            sc.AddSingleton<IGameBackgroundProvider, ManjuuBackgroundProvider>();
            sc.AddSingleton<IGameBackgroundProvider, HappyElementsBackgroundProvider>();

            // 启动页的横幅与资讯。各家接口的形状同样差别很大，
            // 由各自的 Provider 换成统一的 GameContent。
            sc.AddSingleton<LauncherContentProviderRegistry>();
            sc.AddSingleton<IGameLauncherContentProvider, HoYoLauncherContentProvider>();
            sc.AddSingleton<IGameLauncherContentProvider, KuroLauncherContentProvider>();
            sc.AddSingleton<IGameLauncherContentProvider, GryphlineLauncherContentProvider>();
            sc.AddSingleton<IGameLauncherContentProvider, HottaLauncherContentProvider>();
            sc.AddSingleton<IGameLauncherContentProvider, HappyElementsLauncherContentProvider>();

            // 米哈游以外的游戏内公告，米哈游那边是官方网页，另有一套。
            // 异环没有：游戏内的公告由游戏服务器下发，找不到公开的数据来源，所以不放公告按钮
            sc.AddSingleton<GameNoticeProviderRegistry>();
            sc.AddSingleton<KuroGameNoticeProvider>();
            sc.AddSingleton<IGameNoticeProvider>(sp => sp.GetRequiredService<KuroGameNoticeProvider>());
            sc.AddSingleton<IGameNoticeProvider, GryphlineGameNoticeProvider>();

            // 启动页的角色卡片，米哈游那边是实时便笺，另有一套
            sc.AddSingleton<RoleCardProviderRegistry>();
            sc.AddSingleton<KuroPlayerClient>();
            sc.AddSingleton<IGameRoleCardProvider, KuroRoleCardProvider>();
            sc.AddSingleton<SkportClient>();
            sc.AddSingleton<IGameRoleCardProvider, GryphlineRoleCardProvider>();

            sc.AddSingleton<BackgroundService>();
            sc.AddSingleton<GameLauncherService>();
            sc.AddSingleton<GamePackageService>();
            sc.AddSingleton<PlayTimeRecordService>();
            sc.AddSingleton<PlayTimeStatsService>();
            sc.AddSingleton<GameNoticeService>();
            sc.AddSingleton<SetupService>();

            sc.AddSingleton<GenshinGachaClient>();
            sc.AddSingleton<StarRailGachaClient>();
            sc.AddSingleton<ZZZGachaClient>();
            sc.AddSingleton<GenshinGachaService>();
            sc.AddSingleton<StarRailGachaService>();
            sc.AddSingleton<ZZZGachaService>();
            sc.AddSingleton<UIGFGachaService>();

            // 抽卡记录：按供应商提供服务，页面不认识具体游戏
            sc.AddSingleton<GachaProviderRegistry>();
            sc.AddSingleton<IGameGachaProvider, HoYoGachaProvider>();
            sc.AddSingleton<KuroGachaClient>();
            sc.AddSingleton<WuwaGachaService>();
            sc.AddSingleton<IGameGachaProvider, KuroGachaProvider>();
            sc.AddSingleton<GryphlineGachaClient>();
            sc.AddSingleton<EndfieldGachaService>();
            sc.AddSingleton<IGameGachaProvider, GryphlineGachaProvider>();
            sc.AddSingleton<HottaGachaClient>();
            sc.AddSingleton<NteGachaService>();
            sc.AddSingleton<IGameGachaProvider, HottaGachaProvider>();
            sc.AddSingleton<GenshinBeyondGachaClient>();
            sc.AddSingleton<GenshinBeyondGachaService>();

            // 画面设置：分辨率与窗口模式，各引擎存的位置不同
            sc.AddSingleton<GameSettingProviderRegistry>();
            sc.AddSingleton<IGameSettingProvider, HoYoGameSettingProvider>();
            sc.AddSingleton<IGameSettingProvider>(sp => new UnrealGameSettingProvider(
                KuroGameMapping.ProviderId,
                key => Path.Join(GameLauncherService.GetGameInstallPath(key), KuroGameMapping.GameUserSettingsRelativePath),
                sp.GetRequiredService<ILogger<UnrealGameSettingProvider>>()));
            sc.AddSingleton<IGameSettingProvider>(sp => new UnrealGameSettingProvider(
                HottaGameMapping.ProviderId,
                HottaGameMapping.GetGameUserSettingsPath,
                sp.GetRequiredService<ILogger<UnrealGameSettingProvider>>()));
            // 白银之城的 Saved 在游戏目录里，跟着游戏目录走
            sc.AddSingleton<IGameSettingProvider>(sp => new UnrealGameSettingProvider(
                HappyElementsGameMapping.ProviderId,
                key => key == HappyElementsGameMapping.SilverPalaceGlobal ? HappyElementsGameMapping.GetGameUserSettingsPath(GameLauncherService.GetGameInstallPath(key)) : null,
                sp.GetRequiredService<ILogger<UnrealGameSettingProvider>>()));
            sc.AddSingleton<IGameSettingProvider>(sp => new UnityGameSettingProvider(
                GryphlineGameMapping.ProviderId,
                GryphlineGameMapping.UnityCompanyKeyPath,
                sp.GetRequiredService<ILogger<UnityGameSettingProvider>>()));
            sc.AddSingleton<IGameSettingProvider>(sp => new UnityGameSettingProvider(
                ManjuuGameMapping.ProviderId,
                ManjuuGameMapping.UnityCompanyKeyPath,
                sp.GetRequiredService<ILogger<UnityGameSettingProvider>>()));

            sc.AddSingleton<HoyolabClient>();
            sc.AddSingleton<HyperionClient>();
            sc.AddSingleton<GameRecordService>();

            sc.AddSingleton<SelfQueryClient>();
            sc.AddSingleton<SelfQueryService>();

            sc.AddHttpClient<ReleaseClient>().ConfigStarwardHttpClient();
            sc.AddTransient<UpdateService>();

            sc.AddSingleton<RpcService>();
            sc.AddSingleton<GameInstallService>();
            // 非米哈游游戏由 Starward 自己的下载器安装：这里只提供界面要的安装包信息，
            // 真正的下载在 RPC 进程里由各家的 IGameInstallVendor 完成
            sc.AddSingleton<GamePackageInfoProviderRegistry>();
            // 游戏设置的「游戏资源包」页与安装共用同一个实例，线上配置只缓存一份
            sc.AddSingleton<KuroPackageInfoProvider>();
            sc.AddSingleton<IGamePackageInfoProvider>(sp => sp.GetRequiredService<KuroPackageInfoProvider>());
            sc.AddSingleton<IGamePackageListProvider>(sp => sp.GetRequiredService<KuroPackageInfoProvider>());
            sc.AddSingleton<GryphlinePackageInfoProvider>();
            sc.AddSingleton<IGamePackageInfoProvider>(sp => sp.GetRequiredService<GryphlinePackageInfoProvider>());
            sc.AddSingleton<IGamePackageListProvider>(sp => sp.GetRequiredService<GryphlinePackageInfoProvider>());
            // 异环不由 Starward 安装，只列得出线上的版本
            sc.AddSingleton<IGamePackageListProvider, HottaPackageListProvider>();

            sc.AddSingleton<GameAuthLoginService>();
            sc.AddSingleton<GameAccountService>();

            sc.AddSingleton<ScreenCaptureService>();

            sc.AddHttpClient<LogUploadClient>().ConfigStarwardHttpClient();


            _serviceProvider = sc.BuildServiceProvider();
        }
    }

    /// <summary>
    /// 注册一个游戏与渠道固定、启动流程通用的供应商。
    /// 目录与启动使用 <see cref="SimpleGameCatalogProvider"/> 与 <see cref="SimpleGameLaunchProvider"/>，
    /// 搜索由各供应商自行实现，因为每家写入安装路径的位置都不同。
    /// </summary>
    /// <param name="launchProviderFactory">启动参数要另外决定的游戏传入 <see cref="SimpleGameLaunchProvider"/> 的子类，其余为 null</param>
    private static void AddSimpleGameProvider(IServiceCollection sc, string providerId, Func<IReadOnlyList<GameDescriptor>> descriptorFactory,
                                              Func<IGameCatalogProvider, IGameLaunchSettings, SimpleGameLaunchProvider>? launchProviderFactory = null)
    {
        // 图标从已安装游戏的可执行文件中提取，不把美术资源复制进代码仓库
        sc.AddSingleton<IGameCatalogProvider>(sp => new LocalIconGameCatalogProvider(
            new SimpleGameCatalogProvider(providerId, descriptorFactory),
            sp.GetRequiredService<ILogger<LocalIconGameCatalogProvider>>()));
        sc.AddSingleton<IGameLaunchProvider>(sp =>
        {
            var catalog = new SimpleGameCatalogProvider(providerId, descriptorFactory);
            var settings = sp.GetRequiredService<IGameLaunchSettings>();
            return launchProviderFactory?.Invoke(catalog, settings) ?? new SimpleGameLaunchProvider(providerId, catalog, settings);
        });
    }


    public static T GetService<T>()
    {
        BuildServiceProvider();
        return _serviceProvider.GetService<T>()!;
    }

    public static ILogger<T> GetLogger<T>()
    {
        BuildServiceProvider();
        return _serviceProvider.GetService<ILogger<T>>()!;
    }

    public static SqliteConnection CreateDatabaseConnection()
    {
        return DatabaseService.CreateConnection();
    }


    private static void ConfigDefaultHttpClient(this IHttpClientBuilder builder)
    {
        builder.RemoveAllLoggers();
        builder.ConfigureHttpClient(client =>
        {
            client.DefaultRequestHeaders.Clear();
#if DEBUG
            client.DefaultRequestHeaders.Add("User-Agent", $"Starward.Debug/{AppVersion}");
#else
            client.DefaultRequestHeaders.Add("User-Agent", $"Starward/{AppVersion}");
#endif
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
        });
        builder.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            EnableMultipleHttp2Connections = true,
            EnableMultipleHttp3Connections = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            // 域名有多个地址、其中一个不通时，不必等 21 秒的 TCP 超时才换下一个
            ConnectCallback = FastFallbackConnector.ConnectAsync,
        });
    }


    private static void ConfigStarwardHttpClient(this IHttpClientBuilder builder)
    {
        builder.RemoveAllLoggers();
        builder.ConfigureHttpClient(client =>
        {
            client.DefaultRequestHeaders.Clear();
#if DEBUG
            client.DefaultRequestHeaders.Add("User-Agent", $"Starward.Debug/{AppVersion}");
#else
            client.DefaultRequestHeaders.Add("User-Agent", $"Starward/{AppVersion}");
#endif
            client.DefaultRequestHeaders.Add("X-Sw-Device-Id", DeviceId.ToString());
            client.DefaultRequestHeaders.Add("X-Sw-Session-Id", SessionId.ToString());
            client.DefaultRequestHeaders.Add("X-Sw-App-Version", AppVersion);
            client.DefaultRequestHeaders.Add("X-Sw-App-Type", "Desktop");
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
        });
        builder.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            EnableMultipleHttp2Connections = true,
            EnableMultipleHttp3Connections = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            // 域名有多个地址、其中一个不通时，不必等 21 秒的 TCP 超时才换下一个
            ConnectCallback = FastFallbackConnector.ConnectAsync,
        });
    }


}