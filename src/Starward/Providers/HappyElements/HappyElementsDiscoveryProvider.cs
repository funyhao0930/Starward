using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Starward.Core.Games;
using Starward.Core.Games.HappyElements;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Providers.HappyElements;

/// <summary>
/// 搜索已安装的白银之城。
/// <para/>
/// 官方启动器在 HKLM 卸载项写入 InstallLocation（启动器根目录），游戏目录可以在启动器里另选，
/// 实际位置记在 %APPDATA%\SilverPalaceLauncherGlobal\game_install_binding.conf.dat。
/// 最新版本要走加密的官方接口，理由见 <see cref="HappyElementsGameMapping"/>，因此不查。
/// </summary>
internal class HappyElementsDiscoveryProvider : UninstallRegistryDiscoveryProvider
{

    public HappyElementsDiscoveryProvider(ILogger<HappyElementsDiscoveryProvider> logger)
        : base(logger, new SimpleGameCatalogProvider(HappyElementsGameMapping.ProviderId, HappyElementsGameMapping.GetDescriptors))
    {

    }


    public override string ProviderId => HappyElementsGameMapping.ProviderId;


    protected override IReadOnlyList<GameKey> SupportedGameKeys => HappyElementsGameMapping.SupportedGameKeys;


    protected override string? GetUninstallKeyName(GameKey key)
    {
        return key == HappyElementsGameMapping.SilverPalaceGlobal ? HappyElementsGameMapping.GlobalUninstallKey : null;
    }


    /// <summary>
    /// 先看启动器记下的游戏目录，读不到才用启动器根目录下的默认目录
    /// </summary>
    protected override string? ResolveGameFolder(GameKey key, string installLocation)
    {
        if (key != HappyElementsGameMapping.SilverPalaceGlobal)
        {
            return null;
        }
        if (GetBoundGameFolder() is string bound && Directory.Exists(bound))
        {
            return bound;
        }
        return Path.Join(installLocation, HappyElementsGameMapping.DefaultGameFolderName);
    }


    /// <summary>
    /// 本地版本号：先看热更后的 SilverPalace\Saved\Version\Version.txt（<c>1.0.0.17</c>），
    /// 还没跑过游戏时才用底包的 SilverPalace\Content\Paks\version.txt（<c>version: 1.0.0.0</c>）
    /// </summary>
    public override async ValueTask<Version?> GetLocalVersionAsync(GameKey key, string installPath, CancellationToken cancellationToken = default)
    {
        if (key != HappyElementsGameMapping.SilverPalaceGlobal || string.IsNullOrWhiteSpace(installPath))
        {
            return null;
        }
        try
        {
            string? hotfix = await ReadIfExistsAsync(Path.Join(installPath, HappyElementsGameMapping.HotfixVersionFileRelativePath), cancellationToken);
            string? package = await ReadIfExistsAsync(Path.Join(installPath, HappyElementsGameMapping.PackageVersionFileRelativePath), cancellationToken);
            return HappyElementsGameMapping.ResolveLocalVersion(hotfix, package);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogWarning(ex, "Read Silver Palace local version");
        }
        return null;
    }


    private static async Task<string?> ReadIfExistsAsync(string file, CancellationToken cancellationToken)
    {
        return File.Exists(file) ? await File.ReadAllTextAsync(file, cancellationToken) : null;
    }


    /// <summary>
    /// 官方启动器的入口 Launcher.exe，找不到返回 null。
    /// 卸载项的 DisplayIcon 就是它的完整路径，没有时用 InstallLocation 拼。
    /// </summary>
    public static string? GetLauncherExecutablePath()
    {
        foreach (string root in UninstallRoots)
        {
            try
            {
                using RegistryKey? entry = Registry.LocalMachine.OpenSubKey($@"{root}\{HappyElementsGameMapping.GlobalUninstallKey}");
                if (entry is null)
                {
                    continue;
                }
                if (entry.GetValue("DisplayIcon") is string icon
                    && icon.Trim().Trim('"') is string iconPath
                    && string.Equals(Path.GetFileName(iconPath), HappyElementsGameMapping.LauncherExecutableName, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(iconPath))
                {
                    return iconPath;
                }
                if (entry.GetValue("InstallLocation") is string location && !string.IsNullOrWhiteSpace(location))
                {
                    string path = Path.Join(location.Trim().Trim('"'), HappyElementsGameMapping.LauncherExecutableName);
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }
            }
            catch
            {

            }
        }
        return null;
    }


    private static readonly string[] UninstallRoots =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    ];


    /// <summary>
    /// 官方启动器的数据目录 %APPDATA%\SilverPalaceLauncherGlobal
    /// </summary>
    public static string GetLauncherDataFolder()
    {
        return Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), HappyElementsGameMapping.LauncherDataFolderName);
    }


    /// <summary>
    /// 官方启动器当前的显示语言（如 zh_TW），记在卸载项的 language；读不到返回 null
    /// </summary>
    public static string? GetLauncherLanguage()
    {
        foreach (string root in UninstallRoots)
        {
            try
            {
                using RegistryKey? entry = Registry.LocalMachine.OpenSubKey($@"{root}\{HappyElementsGameMapping.GlobalUninstallKey}");
                if (entry?.GetValue(HappyElementsGameMapping.LauncherLanguageValueName) is string language && !string.IsNullOrWhiteSpace(language))
                {
                    return language.Trim();
                }
            }
            catch
            {

            }
        }
        return null;
    }


    private string? GetBoundGameFolder()
    {
        try
        {
            string file = Path.Join(GetLauncherDataFolder(), HappyElementsGameMapping.InstallBindingFileName);
            if (File.Exists(file))
            {
                return HappyElementsGameMapping.ParseInstallBindingPath(File.ReadAllText(file));
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Read Silver Palace install binding");
        }
        return null;
    }

}
