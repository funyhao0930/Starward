using System.Text.Json;
using System.Text.RegularExpressions;

namespace Starward.Core.Games.HappyElements;

/// <summary>
/// 白银之城（Silver Palace），乐元素（Happy Elements）出品，虚幻 5 引擎，带 ACE 反作弊。
/// <para/>
/// 不实现下载与更新。启动相关的资料都来自本机官方启动器写下的注册表与数据目录；
/// 首页背景、横幅与资讯来自官方启动器缓存的模板，见 <c>Starward.Core.Launcher.HappyElements</c>。
/// 官方启动器（Qt）的接口 <c>launch-server-ob.silverpalacegame.com/api/v2/…</c> 全部要过它自带的
/// LysCrypto：请求要带 <c>Lys-Service</c>、<c>Lys-Client-Pub</c>、<c>Lys-Sign</c> 等标头并加密，回应也是加密的。
/// 照其他厂商的惯例不把密钥搬进来，因此读不到官方公布的最新版本。
/// </summary>
public static class HappyElementsGameMapping
{

    public const string ProviderId = "happyelements";


    /// <summary>
    /// 白银之城
    /// </summary>
    public const string SilverPalace = "silverpalace";


    /// <summary>
    /// 全球服。游戏包里的 <c>SilverPalace\Saved\Env\LaunchEnv.ini</c> 写的是 <c>LaunchRegion=glb_release</c>，
    /// 简繁中文、英日韩等语言都是同一个服，语言只影响启动器与游戏的显示。
    /// </summary>
    public static GameKey SilverPalaceGlobal { get; } = new(ProviderId, SilverPalace, GameChannelIds.Global);


    /// <summary>
    /// 全球服在 HKLM 卸载项中的键名，InstallLocation 是官方启动器的根目录（如 D:\SilverPalaceLauncherGlobal）。
    /// 同一个键的 DisplayVersion 是启动器自己的版本（1.2.8.2345），不是游戏版本。
    /// </summary>
    public const string GlobalUninstallKey = "SilverPalaceLauncherGlobal";


    /// <summary>
    /// 卸载项里记着启动器显示语言的值，如 <c>zh_TW</c>，写法与启动器模板的语言代号相同
    /// </summary>
    public const string LauncherLanguageValueName = "language";


    /// <summary>
    /// 官方启动器的入口，位于启动器根目录，开始菜单捷径指的就是它
    /// </summary>
    public const string LauncherExecutableName = "Launcher.exe";


    /// <summary>
    /// 真正的启动器进程（不带 .exe）。<see cref="LauncherExecutableName"/> 只是引导程序，
    /// 它拉起启动器根目录下版本目录（如 1.2.8.2345）里的 SilverPalaceLauncherGlobal.exe
    /// </summary>
    public const string LauncherProcessNameWithoutExtension = "SilverPalaceLauncherGlobal";


    /// <summary>
    /// 官方启动器的数据目录名，位于 %APPDATA% 下（不在启动器根目录里）
    /// </summary>
    public const string LauncherDataFolderName = "SilverPalaceLauncherGlobal";


    /// <summary>
    /// 官方启动器记下游戏目录的文件，相对于数据目录。
    /// 内容第一行是 JSON：<c>[{"SilverPalacerPath":"D:\\…\\Silver Palace","version":1}]</c>，第二行是校验值。
    /// 键名里多出来的 r 是官方的写法。
    /// </summary>
    public const string InstallBindingFileName = "game_install_binding.conf.dat";


    /// <summary>
    /// <see cref="InstallBindingFileName"/> 里游戏目录的键名
    /// </summary>
    public const string InstallBindingPathPropertyName = "SilverPalacerPath";


    /// <summary>
    /// 默认的游戏目录名，相对于官方启动器的根目录。游戏目录可以在启动器里改，
    /// 以 <see cref="InstallBindingFileName"/> 为准，这里只是读不到时的后备。
    /// </summary>
    public const string DefaultGameFolderName = "Silver Palace";


    /// <summary>
    /// 游戏热更之后的版本，相对于游戏目录，内容只有版本号本身，如 <c>1.0.0.17</c>。
    /// 游戏第一次跑完热更才会写下，比 <see cref="PackageVersionFileRelativePath"/> 新，有它就以它为准。
    /// </summary>
    public const string HotfixVersionFileRelativePath = @"SilverPalace\Saved\Version\Version.txt";


    /// <summary>
    /// 游戏包（底包）里的版本文件，相对于游戏目录，内容是 <c>version: 1.0.0.0</c>。
    /// 热更不会改它：公测包热更到 1.0.0.17 之后这里仍是 1.0.0.0，只在还没跑过游戏时当后备。
    /// </summary>
    public const string PackageVersionFileRelativePath = @"SilverPalace\Content\Paks\version.txt";


    /// <summary>
    /// 两种写法都认：<c>version: 1.0.0.0</c> 与单独的 <c>1.0.0.17</c>
    /// </summary>
    private static readonly Regex VersionRegex = new(@"(?mi)^[ \t]*(?:version[ \t]*[:=][ \t]*)?([0-9]+(?:\.[0-9]+){1,3})[ \t]*$", RegexOptions.Compiled);


    /// <summary>
    /// 虚幻的画面设置，相对于游戏目录。白银之城的 Saved 放在游戏目录里，不在 %LOCALAPPDATA%。
    /// </summary>
    public const string GameUserSettingsRelativePath = @"SilverPalace\Saved\Config\WindowsClient\GameUserSettings.ini";


    /// <summary>
    /// 从游戏包的版本文件读出版本号，读不到返回 null
    /// </summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        // 直接拿字节解码时可能留着 BOM，^ 就对不上第一行
        Match match = VersionRegex.Match(text.TrimStart('﻿'));
        return match.Success && Version.TryParse(match.Groups[1].Value, out Version? version) ? version : null;
    }


    /// <summary>
    /// 本地版本：先看热更后的版本，没有（还没跑过游戏）才用底包的版本
    /// </summary>
    /// <param name="hotfixVersionText"><see cref="HotfixVersionFileRelativePath"/> 的内容，文件不在时为 null</param>
    /// <param name="packageVersionText"><see cref="PackageVersionFileRelativePath"/> 的内容，文件不在时为 null</param>
    public static Version? ResolveLocalVersion(string? hotfixVersionText, string? packageVersionText)
    {
        return ParseVersion(hotfixVersionText) ?? ParseVersion(packageVersionText);
    }


    /// <summary>
    /// 从 <see cref="InstallBindingFileName"/> 的内容读出游戏目录，读不到返回 null。
    /// 只解析第一行，第二行的校验值不管。
    /// </summary>
    public static string? ParseInstallBindingPath(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        string firstLine = text.Split('\n', 2)[0].Trim();
        try
        {
            using JsonDocument document = JsonDocument.Parse(firstLine);
            IEnumerable<JsonElement> items = document.RootElement.ValueKind switch
            {
                JsonValueKind.Array => document.RootElement.EnumerateArray(),
                JsonValueKind.Object => [document.RootElement],
                _ => [],
            };
            foreach (JsonElement item in items)
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty(InstallBindingPathPropertyName, out JsonElement path)
                    && path.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(path.GetString()))
                {
                    return path.GetString()!.Trim();
                }
            }
        }
        catch (JsonException)
        {

        }
        return null;
    }


    public static IReadOnlyList<GameKey> SupportedGameKeys { get; } = new[] { SilverPalaceGlobal }.AsReadOnly();


    /// <summary>
    /// 本供应商支持的功能。没有实现下载器，因此不包含 Install、Update、Repair。
    /// <para/>
    /// 没有抽卡：破幕记录是游戏内嵌网页，网址里的 ticket 是一次性的，游戏自己打开页面时就用掉了，
    /// 换来的 Bearer token 只在网页内存里，不落盘（2026-12-15 实测），Starward 拿不到能用的授权。
    /// </summary>
    public const GameCapability Capabilities = GameCapability.Launch
                                             | GameCapability.Discovery
                                             | GameCapability.VersionCheck
                                             | GameCapability.PlayTime
                                             | GameCapability.Announcement
                                             | GameCapability.GameSetting
                                             | GameCapability.Screenshot;


    /// <summary>
    /// 游戏拍照模式存图的目录：{用户}\Pictures\Silver Palace\Photo，
    /// 文件名是 Photo_yyyyMMdd_HHmmss.png，时间是 UTC（2026-12-15 实测）。
    /// </summary>
    public static string ScreenshotFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Silver Palace", "Photo");


    /// <summary>
    /// 虚幻的画面设置文件，游戏目录为空时返回 null
    /// </summary>
    public static string? GetGameUserSettingsPath(string? installPath)
    {
        return string.IsNullOrWhiteSpace(installPath) ? null : Path.Combine(installPath, GameUserSettingsRelativePath);
    }


    public static IReadOnlyList<GameDescriptor> GetDescriptors()
    {
        return new[]
        {
            new GameDescriptor
            {
                Key = SilverPalaceGlobal,
                DisplayName = CoreLang.Game_SilverPalace,
                ChannelName = CoreLang.GameServer_GlobalServer,
                IconUri = "ms-appx:///Assets/Image/Transparent.png",
                // 图标平时从游戏的可执行文件抽，下载完之前抽不到，先用官方启动器 Launcher.exe 内嵌的 App 图标
                FallbackIconUri = "ms-appx:///Images/HappyElements/SilverPalace_Icon.png",
                ChannelIconUri = "ms-appx:///Assets/Image/Transparent.png",
                // 游戏选择器的卡片图，规格照米哈游的 416×234 缩略图加同尺寸透明 Logo，
                // 取自官方启动器的公测主视觉，放在 Images\HappyElements。与其他游戏一样用最初的主视觉，不跟版本换。
                ThumbnailUri = "ms-appx:///Images/HappyElements/SilverPalace_Thumbnail.jpg",
                LogoUri = "ms-appx:///Images/HappyElements/SilverPalace_Logo.png",
                // 安装目录是游戏目录（不是启动器根目录），游戏根目录的 SilverPalaceClient.exe 是虚幻的引导程序，
                // 真正的游戏进程是它拉起的 Shipping。这里仍然写引导程序：
                // 应用靠它判断「已安装」并抽图标，实际启动的却是官方启动器，见 HappyElementsGameLaunchProvider。
                ExecutableName = "SilverPalaceClient.exe",
                ProcessName = "SilverPalaceClient-Win64-Shipping.exe",
                // 要先在官方启动器里按开始游戏，启动器可能还要先校验资源，游戏进程会晚很久才出现
                ProcessStartTimeout = TimeSpan.FromMinutes(10),
                // Launcher.exe 只是引导程序，真正的启动器是版本目录里的 SilverPalaceLauncherGlobal.exe，
                // 它开着就表示玩家还在启动器里（2026-12-19 在启动器里超过 10 分钟，游玩时间整段没记到）
                LauncherProcessName = LauncherProcessNameWithoutExtension,
                ScreenshotPaths = [ScreenshotFolder],
                Capabilities = Capabilities,
            },
        }.AsReadOnly();
    }

}
