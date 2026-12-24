using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.RPC.GameInstall;
using Xunit;

namespace Starward.RPC.Tests.GameInstall;

/// <summary>
/// 更新完成后清理旧文件。这时游戏已经是新版本了，删不掉的文件只能跳过，不能让整个任务显示失败。
/// </summary>
public sealed class ClearDeprecatedFilesTests : IDisposable
{

    private readonly string _root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));


    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }


    private string Write(string name)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, name);
        return path;
    }


    [Fact]
    public void LockedFiles_AreSkippedAndTheRestIsStillDeleted()
    {
        string game = Write("Game.exe");
        string lockedOld = Write("old1.dll");
        string old = Write("old2.dll");
        string lockedTmp = Write(@"Data\a_tmp");
        string tmp = Write(@"Data\b_tmp");
        string hdiff = Write(@"Data\c.hdiff");
        string lockedChunk = Write(@"chunk\1");
        string ldiff = Write(@"ldiff\1");
        string staging = Write(@"staging\1");
        var context = new GameInstallContext
        {
            GameId = new GameId { GameBiz = GameBiz.hk4e_global, Id = "test" },
            InstallPath = _root,
            Operation = GameInstallOperation.Update,
            DeprecatedFileConfig = new GameDeprecatedFileConfig
            {
                DeprecatedFiles = [new GameDeprecatedFile { Name = "old1.dll" }, new GameDeprecatedFile { Name = "old2.dll" }, new GameDeprecatedFile { Name = "missing.dll" }],
            },
        };
        using var provider = new ServiceCollection().BuildServiceProvider();
        var service = new GameInstallService(NullLogger<GameInstallService>.Instance, provider, null!, []);

        using (File.Open(lockedOld, FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(lockedTmp, FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(lockedChunk, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            service.ClearDeprecatedFiles(context);
        }

        Assert.All((string[])[game, lockedOld, lockedTmp, lockedChunk], x => Assert.True(File.Exists(x), x));
        Assert.All((string[])[old, tmp, hdiff, ldiff, staging], x => Assert.False(File.Exists(x), x));
    }

}
