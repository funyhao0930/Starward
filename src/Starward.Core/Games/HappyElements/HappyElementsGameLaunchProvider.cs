namespace Starward.Core.Games.HappyElements;

/// <summary>
/// 白银之城的启动。和异环、终末地一样，只能请官方启动器代为启动，再按进程名追踪游戏本体。
/// <para/>
/// 官方启动器（2026-12-11，1.2.8.2345）启动游戏的命令，解开它的日志后是：
/// <code>SilverPalaceClient.exe -Key=&lt;每次都不同的一串&gt; -ClickId= --enable-metrics --log-level=info</code>
/// 另外设了环境变量 <c>HESDK_LAUNCHER_DIR=&lt;启动器根目录&gt;\1.2.8.2345</c>，并记下 oneTimeLaunchParamFlag。
/// <c>-Key</c> 是启动器当场产生的一次性凭证，来源是它加密的接口，不能重用也不该仿造。实测：
/// <list type="bullet">
/// <item>直接运行 SilverPalaceClient.exe：Shipping 进程拉起后不到 40 秒就自己退出，网络模块都没加载；</item>
/// <item>开着官方启动器、补上 HESDK_LAUNCHER_DIR 与其余参数，只少 -Key：同样在 26 秒内退出，也没有窗口。</item>
/// </list>
/// 官方启动器没有「直接开始游戏」的命令行开关或网址协议，只有 <c>--from-startmenu</c> 这类来源标记，
/// 所以这里只是打开官方启动器（与开始菜单的捷径相同），开始游戏仍要在启动器里按。
/// 官方启动器启动游戏时不带 Starward 的自定义参数。
/// </summary>
public class HappyElementsGameLaunchProvider : SimpleGameLaunchProvider
{

    /// <summary>
    /// 开始菜单捷径打开官方启动器时带的参数
    /// </summary>
    public const string LauncherArgument = "--from-startmenu";


    private readonly Func<string?> _launcherPathResolver;


    /// <param name="launcherPathResolver">找官方启动器入口 Launcher.exe 的完整路径，找不到返回 null。
    /// 游戏目录可以另选，不一定在启动器根目录下，所以不从游戏目录往上推，交给应用层按注册表找。</param>
    public HappyElementsGameLaunchProvider(IGameCatalogProvider catalog, IGameLaunchSettings settings, Func<string?> launcherPathResolver)
        : base(HappyElementsGameMapping.ProviderId, catalog, settings)
    {
        _launcherPathResolver = launcherPathResolver;
    }


    public override ValueTask<GameLaunchCommand> CreateLaunchCommandAsync(GameKey key, GameLaunchOptions options, CancellationToken cancellationToken = default)
    {
        string? launcher = _launcherPathResolver();
        if (string.IsNullOrWhiteSpace(launcher) || !File.Exists(launcher))
        {
            // 不退回直接启动：没有启动器发的 -Key，游戏一定会自己退出，玩家只会看到什么都没发生
            throw new FileNotFoundException("Silver Palace official launcher not found", "Launcher.exe");
        }
        return ValueTask.FromResult(new GameLaunchCommand
        {
            FileName = launcher,
            Arguments = LauncherArgument,
            WorkingDirectory = Path.GetDirectoryName(launcher),
            UseShellExecute = true,
            // 启动的是官方启动器，游戏本体要等玩家在启动器里按开始才出现
            TrackByProcessName = true,
        });
    }

}
