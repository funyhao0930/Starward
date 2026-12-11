using Starward.Core.Launcher.HappyElements;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Providers.HappyElements;

/// <summary>
/// 读官方启动器缓存的模板，背景与横幅两个 Provider 共用
/// </summary>
internal static class HappyElementsLauncherTemplateReader
{

    /// <summary>
    /// 模板目录 %APPDATA%\SilverPalaceLauncherGlobal\template
    /// </summary>
    public static string TemplateFolder => Path.Join(HappyElementsDiscoveryProvider.GetLauncherDataFolder(), HappyElementsLauncherTemplate.FolderName);


    /// <summary>
    /// 读出 manifest.json，文件不在或内容不对时返回 null。
    /// 文件名与标题带中文，一律按 UTF-8 读。
    /// </summary>
    public static async Task<HappyElementsLauncherTemplate?> ReadAsync(CancellationToken cancellationToken)
    {
        string file = Path.Join(TemplateFolder, HappyElementsLauncherTemplate.ManifestFileName);
        if (!File.Exists(file))
        {
            return null;
        }
        return HappyElementsLauncherTemplate.Parse(await File.ReadAllTextAsync(file, System.Text.Encoding.UTF8, cancellationToken));
    }


    /// <summary>
    /// 模板里 <c>local</c> 指的本机文件，只接受模板目录里的相对路径，不让清单指到目录外
    /// </summary>
    public static string? GetLocalFile(string? local)
    {
        if (string.IsNullOrWhiteSpace(local) || Path.IsPathRooted(local))
        {
            return null;
        }
        string root = Path.GetFullPath(TemplateFolder) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Join(root, local.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return File.Exists(path) ? path : null;
    }

}
