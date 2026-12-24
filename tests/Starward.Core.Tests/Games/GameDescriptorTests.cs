using Starward.Core.Games;
using Starward.Core.Games.Gryphline;
using Starward.Core.Games.HappyElements;
using Starward.Core.Games.HoYo;
using Starward.Core.Games.Hotta;
using Starward.Core.Games.Kuro;
using Starward.Core.Games.Manjuu;
using Xunit;

namespace Starward.Core.Tests.Games;

/// <summary>
/// GameDescriptor 的能力判断
/// </summary>
public class GameDescriptorTests
{

    private static GameDescriptor Create(GameCapability capabilities) => new()
    {
        Key = new GameKey("kuro", "wuwa", "cn"),
        DisplayName = "Wuthering Waves",
        Capabilities = capabilities,
    };


    /// <summary>
    /// 只支持启动的非米哈游游戏
    /// </summary>
    [Fact]
    public void HasCapability_LaunchOnlyGame()
    {
        GameDescriptor descriptor = Create(GameCapability.Launch | GameCapability.Discovery
                                         | GameCapability.Screenshot | GameCapability.PlayTime);

        Assert.True(descriptor.HasCapability(GameCapability.Launch));
        Assert.True(descriptor.HasCapability(GameCapability.Discovery));
        Assert.True(descriptor.HasCapability(GameCapability.Screenshot));
        Assert.True(descriptor.HasCapability(GameCapability.PlayTime));

        Assert.False(descriptor.HasCapability(GameCapability.Gacha));
        Assert.False(descriptor.HasCapability(GameCapability.Install));
        Assert.False(descriptor.HasCapability(GameCapability.GameRecord));
    }


    /// <summary>
    /// 同时判断多个标志时，必须全部满足
    /// </summary>
    [Fact]
    public void HasCapability_RequiresEveryFlag()
    {
        GameDescriptor descriptor = Create(GameCapability.Launch | GameCapability.Screenshot);

        Assert.True(descriptor.HasCapability(GameCapability.Launch | GameCapability.Screenshot));
        Assert.False(descriptor.HasCapability(GameCapability.Launch | GameCapability.Gacha));
    }


    /// <summary>
    /// 要在官方启动器里按开始的游戏，玩家可能在里面停很久。
    /// 没写启动器的进程名，超过等待时间就放弃，整段游玩时间都记不到（异环 2026-12-22 停了 20 分钟）。
    /// </summary>
    [Fact]
    public void GamesBehindAnOfficialLauncher_NameTheLauncherProcess()
    {
        GameDescriptor[] descriptors =
        [
            .. GryphlineGameMapping.GetDescriptors(),
            .. HappyElementsGameMapping.GetDescriptors(),
            .. HottaGameMapping.GetDescriptors(),
            .. KuroGameMapping.GetDescriptors(),
            .. ManjuuGameMapping.GetDescriptors(),
        ];
        var launchers = descriptors.Where(x => x.ProcessStartTimeout >= TimeSpan.FromMinutes(10))
                                   .ToDictionary(x => x.Key.GameId, x => x.LauncherProcessName);

        Assert.Equal(new Dictionary<string, string?>
        {
            [GryphlineGameMapping.Endfield] = "Games",
            [HappyElementsGameMapping.SilverPalace] = "SilverPalaceLauncherGlobal",
            [HottaGameMapping.NevernessToEverness] = "NTETWGame",
        }, launchers);
    }


    [Fact]
    public void HasCapability_NoneIsAlwaysFalse()
    {
        Assert.False(Create(GameCapability.Launch).HasCapability(GameCapability.None));
        Assert.False(Create(GameCapability.None).HasCapability(GameCapability.None));
        Assert.False(Create(GameCapability.None).HasCapability(GameCapability.Launch));
    }


    [Fact]
    public void HoYoDescriptors_ExposeLegacyGameBizForConfigCompatibility()
    {
        var catalog = new HoYoCatalogProvider();
        foreach (GameKey key in HoYoGameMapping.SupportedGameKeys)
        {
            GameDescriptor? descriptor = catalog.GetGame(key);
            Assert.NotNull(descriptor);
            Assert.Equal(HoYoGameMapping.ToGameBiz(key).Value, descriptor.LegacyGameBiz);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.ProviderGameId));
            Assert.False(string.IsNullOrWhiteSpace(descriptor.ExecutableName));
            Assert.True(descriptor.HasCapability(GameCapability.Launch));
        }
    }

}
