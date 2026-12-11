using Starward.Core.Games;
using Starward.Core.Games.Gryphline;
using Starward.Core.Games.HappyElements;
using Starward.Core.Games.HoYo;
using Starward.Core.Games.Hotta;
using Starward.Core.Games.Kuro;
using Starward.Core.Games.Manjuu;
using Starward.Core.Tests.Games.Fakes;
using Xunit;

namespace Starward.Core.Tests.Games;

/// <summary>
/// 只支持启动的三款非米哈游游戏。
/// 全部资料都来自本机官方启动器目录与注册表，没有调用任何在线接口。
/// </summary>
public class NewGameProviderTests
{

    public static TheoryData<GameKey, string, string, GameCapability> Games => new()
    {
        {
            KuroGameMapping.WutheringWavesGlobal,
            @"Wuthering Waves Game\Wuthering Waves.exe",
            "Client-Win64-Shipping",
            KuroGameMapping.Capabilities
        },
        {
            HottaGameMapping.NevernessToEvernessTaiwan,
            @"NTETW\NTETWGame.exe",
            "HTGame",
            HottaGameMapping.Capabilities
        },
        {
            GryphlineGameMapping.EndfieldDefault,
            @"games\EndField Game\Endfield.exe",
            "Endfield",
            GryphlineGameMapping.Capabilities
        },
        {
            ManjuuGameMapping.AzurPromiliaTC,
            @"AzurPromilia_TC_game\AzurPromilia.exe",
            "AzurPromilia",
            ManjuuGameMapping.Capabilities
        },
        {
            HappyElementsGameMapping.SilverPalaceGlobal,
            "SilverPalaceClient.exe",
            "SilverPalaceClient-Win64-Shipping",
            HappyElementsGameMapping.Capabilities
        },
    };


    private static IReadOnlyList<GameDescriptor> AllDescriptors() =>
    [
        .. KuroGameMapping.GetDescriptors(),
        .. HottaGameMapping.GetDescriptors(),
        .. GryphlineGameMapping.GetDescriptors(),
        .. ManjuuGameMapping.GetDescriptors(),
        .. HappyElementsGameMapping.GetDescriptors(),
    ];


    [Theory]
    [MemberData(nameof(Games))]
    public void Descriptor_HasExpectedExecutableProcessAndCapabilities(GameKey key, string exe, string processName, GameCapability capabilities)
    {
        GameDescriptor descriptor = AllDescriptors().First(x => x.Key == key);
        Assert.Equal(exe, descriptor.ExecutableName);
        Assert.Equal(processName, descriptor.ProcessNameWithoutExtension);
        Assert.Equal(capabilities, descriptor.Capabilities);
    }


    /// <summary>
    /// 安装、更新、修复走同一个下载器，要么一起声明，要么都不声明：
    /// 只声明安装的话，装好之后「更新」按钮会接到一个不存在的流程上
    /// </summary>
    [Theory]
    [MemberData(nameof(Games))]
    public void Descriptor_ClaimsDownloadCapabilitiesTogether(GameKey key, string exe, string processName, GameCapability capabilities)
    {
        _ = exe;
        _ = processName;
        _ = capabilities;
        GameDescriptor descriptor = AllDescriptors().First(x => x.Key == key);
        bool install = descriptor.HasCapability(GameCapability.Install);
        Assert.Equal(install, descriptor.HasCapability(GameCapability.Update));
        Assert.Equal(install, descriptor.HasCapability(GameCapability.Repair));
        // 游戏记录与云游戏都依赖米哈游的账号体系，任何一款都不能声明
        Assert.False(descriptor.HasCapability(GameCapability.GameRecord));
        Assert.False(descriptor.HasCapability(GameCapability.CloudGame));
    }


    /// <summary>
    /// 鸣潮（逐个文件下载加 krpdiff 差分）与终末地（按整包清单逐个文件比对）由 Starward 自己的下载器安装、更新、修复；
    /// 异环的外壳同时是登录服务器与更新程序，游戏本体由它负责，这里不声明
    /// </summary>
    [Fact]
    public void WutheringWavesAndEndfield_ClaimTheDownloader()
    {
        const GameCapability download = GameCapability.Install | GameCapability.Update | GameCapability.Repair;
        Assert.True(KuroGameMapping.GetDescriptors()[0].HasCapability(download));
        Assert.True(GryphlineGameMapping.GetDescriptors()[0].HasCapability(download));
        Assert.False(HottaGameMapping.GetDescriptors()[0].HasCapability(GameCapability.Install));
    }


    /// <summary>
    /// 三款游戏都有抽卡记录，因此都声明这个能力。
    /// <para/>
    /// 能力说的是「这款游戏有抽卡」，不是「Starward 已经抓得到」：
    /// 异环没有抽卡记录接口，只能导入第三方抓包工具的导出文件。
    /// 有没有实现由应用层的抽卡供应商注册表决定，本项目看不到。
    /// <para/>
    /// 蓝色星原例外：它也有抽卡，但还没找到能用的记录来源，
    /// 声明了只会在导航里多一个「尚未支持」的占位页，因此暂不声明。
    /// 白银之城同理，公测前还没有可以查的地方。
    /// </summary>
    [Theory]
    [MemberData(nameof(Games))]
    public void Descriptor_ClaimsGachaBecauseTheGameHasIt(GameKey key, string exe, string processName, GameCapability capabilities)
    {
        _ = exe;
        _ = processName;
        _ = capabilities;
        bool expected = key.ProviderId != ManjuuGameMapping.ProviderId && key.ProviderId != HappyElementsGameMapping.ProviderId;
        Assert.Equal(expected, AllDescriptors().First(x => x.Key == key).HasCapability(GameCapability.Gacha));
    }


    /// <summary>
    /// 最小可用的能力组合。
    /// <para/>
    /// 白银之城暂时没有截图：2026-12-14 才公测，截图目录要等实际跑过才知道，不先猜一个空目录。
    /// 确认之后补上截图能力，并把这里的例外拿掉。
    /// </summary>
    [Theory]
    [MemberData(nameof(Games))]
    public void Descriptor_SupportsLaunchDiscoveryScreenshotAndPlayTime(GameKey key, string exe, string processName, GameCapability capabilities)
    {
        _ = exe;
        _ = processName;
        _ = capabilities;
        GameDescriptor descriptor = AllDescriptors().First(x => x.Key == key);
        GameCapability required = GameCapability.Launch | GameCapability.Discovery | GameCapability.PlayTime;
        if (key != HappyElementsGameMapping.SilverPalaceGlobal)
        {
            required |= GameCapability.Screenshot;
        }
        Assert.True(descriptor.HasCapability(required));
    }


    /// <summary>
    /// 终末地的本地版本号文件是加密的，因此不能声明版本检查
    /// </summary>
    [Fact]
    public void Endfield_DoesNotSupportVersionCheck()
    {
        GameDescriptor descriptor = GryphlineGameMapping.GetDescriptors()[0];
        Assert.False(descriptor.HasCapability(GameCapability.VersionCheck));
    }


    [Fact]
    public void WutheringWavesAndNeverness_SupportVersionCheck()
    {
        Assert.True(KuroGameMapping.GetDescriptors()[0].HasCapability(GameCapability.VersionCheck));
        Assert.True(HottaGameMapping.GetDescriptors()[0].HasCapability(GameCapability.VersionCheck));
    }


    /// <summary>
    /// 终末地不需要额外的启动参数。
    /// 鸣潮 3.7.0 起必须带 -krqlv=（资源分级），否则游戏在启动时崩溃（Use launcher to start game!），
    /// 但带哪一档要看本机装了什么，所以不写在游戏描述里，由 KuroGameLaunchProvider 在启动时决定。
    /// </summary>
    [Fact]
    public void Endfield_And_WutheringWaves_HaveNoFixedLaunchArguments()
    {
        Assert.Null(KuroGameMapping.GetDescriptors()[0].LaunchArguments);
        Assert.Null(GryphlineGameMapping.GetDescriptors()[0].LaunchArguments);
    }


    /// <summary>
    /// 异环必须经过官方登录外壳启动。
    /// <para/>
    /// 直接启动 HTGame.exe 能进游戏，但只会是国际服：区服由外壳通过
    /// 共享内存握手传给游戏，游戏本体没有任何区服相关的命令行开关。
    /// 因此启动的是外壳，而游玩时间按它拉起的游戏本体计算。
    /// </summary>
    [Fact]
    public void Neverness_LaunchesThroughTheOfficialShell()
    {
        GameDescriptor descriptor = HottaGameMapping.GetDescriptors()[0];
        Assert.Equal("NTETWGame.exe", Path.GetFileName(descriptor.ExecutableName));
        Assert.Equal("/launcher", descriptor.LaunchArguments);
        Assert.Equal("HTGame.exe", descriptor.ProcessName);
        Assert.Equal("tw", descriptor.Key.ChannelId);
    }


    /// <summary>
    /// 外壳与游戏本体是两个进程，必须按进程名而不是进程 ID 记录游玩时间
    /// </summary>
    [Fact]
    public async Task Neverness_TracksPlayTimeByProcessName()
    {
        string root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));
        try
        {
            GameDescriptor descriptor = HottaGameMapping.GetDescriptors()[0];
            string exe = Path.Combine(root, descriptor.ExecutableName!);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");

            var catalog = new SimpleGameCatalogProvider(HottaGameMapping.ProviderId, HottaGameMapping.GetDescriptors);
            var provider = new SimpleGameLaunchProvider(HottaGameMapping.ProviderId, catalog, new FakeGameLaunchSettings());
            GameLaunchCommand command = await provider.CreateLaunchCommandAsync(
                descriptor.Key,
                new GameLaunchOptions { InstallPath = root },
                TestContext.Current.CancellationToken);

            Assert.True(command.TrackByProcessName);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }


    /// <summary>
    /// 终末地会检查父进程是不是官方启动器，装了官方启动器时要经它的 deep link 启动，
    /// 游戏本体由启动器拉起，按进程名记录游玩时间
    /// </summary>
    [Fact]
    public async Task Endfield_StartsThroughOfficialLauncherWhenPresent()
    {
        string root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));
        try
        {
            GameDescriptor descriptor = GryphlineGameMapping.GetDescriptors()[0];
            string exe = Path.Combine(root, descriptor.ExecutableName!);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");
            File.WriteAllText(Path.Combine(root, GryphlineGameLaunchProvider.LauncherExecutableName), "");

            var catalog = new SimpleGameCatalogProvider(GryphlineGameMapping.ProviderId, GryphlineGameMapping.GetDescriptors);
            var provider = new GryphlineGameLaunchProvider(catalog, new FakeGameLaunchSettings { EnableDX11 = true });
            GameLaunchCommand command = await provider.CreateLaunchCommandAsync(
                descriptor.Key,
                new GameLaunchOptions { InstallPath = root },
                TestContext.Current.CancellationToken);

            Assert.Equal(Path.Combine(root, "Launcher.exe"), command.FileName);
            Assert.Equal("\"gryphlinklauncher-TiaytKBUIEdoEwRT://start?ta=endfield\"", command.Arguments);
            Assert.True(command.TrackByProcessName);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }


    /// <summary>
    /// 只用 Starward 装了游戏本体、没有官方启动器时，照旧直接启动游戏
    /// </summary>
    [Fact]
    public async Task Endfield_FallsBackToGameExeWithoutOfficialLauncher()
    {
        string root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));
        try
        {
            GameDescriptor descriptor = GryphlineGameMapping.GetDescriptors()[0];
            string exe = Path.Combine(root, descriptor.ExecutableName!);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");

            var catalog = new SimpleGameCatalogProvider(GryphlineGameMapping.ProviderId, GryphlineGameMapping.GetDescriptors);
            var provider = new GryphlineGameLaunchProvider(catalog, new FakeGameLaunchSettings { EnableDX11 = true });
            GameLaunchCommand command = await provider.CreateLaunchCommandAsync(
                descriptor.Key,
                new GameLaunchOptions { InstallPath = root },
                TestContext.Current.CancellationToken);

            Assert.Equal(exe, command.FileName);
            Assert.Contains("-force-d3d11", command.Arguments, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }


    /// <summary>
    /// DX11 与停用 DLSS 的开关写法各游戏不同，必须由游戏描述给出而不是写死在启动代码里。
    /// 终末地是 Unity，鸣潮是虚幻，两边的参数不一样。
    /// </summary>
    [Fact]
    public void Descriptors_CarryTheirOwnLaunchOptionArguments()
    {
        GameDescriptor wuwa = AllDescriptors().First(x => x.Key == KuroGameMapping.WutheringWavesGlobal);
        Assert.Equal("-dx11", wuwa.DX11LaunchArgument);
        Assert.Equal("-slno", wuwa.DisableDlssLaunchArgument);

        GameDescriptor endfield = AllDescriptors().First(x => x.Key == GryphlineGameMapping.EndfieldDefault);
        Assert.Equal("-force-d3d11", endfield.DX11LaunchArgument);
        // 终末地的官方启动器没有这个选项，界面上也不该显示
        Assert.Null(endfield.DisableDlssLaunchArgument);

        // 异环两个开关都没有
        GameDescriptor nte = AllDescriptors().First(x => x.Key == HottaGameMapping.NevernessToEvernessTaiwan);
        Assert.Null(nte.DX11LaunchArgument);
        Assert.Null(nte.DisableDlssLaunchArgument);
    }


    /// <summary>
    /// 勾选后附加的是游戏描述里的参数，两个开关可以同时打开
    /// </summary>
    [Fact]
    public async Task Wuthering_AppendsItsOwnDX11AndDlssArguments()
    {
        string root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));
        try
        {
            GameDescriptor descriptor = KuroGameMapping.GetDescriptors()[0];
            string exe = Path.Combine(root, descriptor.ExecutableName!);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");

            var catalog = new SimpleGameCatalogProvider(KuroGameMapping.ProviderId, KuroGameMapping.GetDescriptors);
            var settings = new FakeGameLaunchSettings { EnableDX11 = true, DisableDlss = true };
            var provider = new KuroGameLaunchProvider(catalog, settings);
            GameLaunchCommand command = await provider.CreateLaunchCommandAsync(
                descriptor.Key,
                new GameLaunchOptions { InstallPath = root },
                TestContext.Current.CancellationToken);

            Assert.Contains("-dx11", command.Arguments, StringComparison.Ordinal);
            Assert.Contains("-slno", command.Arguments, StringComparison.Ordinal);
            // 3.7.0 起不带 -krqlv 会崩溃在「Use launcher to start game!」；
            // 这里没有放任何分级目录，退回官方的默认值 HD
            Assert.Contains("-krqlv=hd", command.Arguments, StringComparison.Ordinal);
            // Unity 的写法不能跑到虚幻游戏上
            Assert.DoesNotContain("-force-d3d11", command.Arguments, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }


    /// <summary>
    /// 没有对应参数的游戏，即使设置里打开了开关也不能凭空加参数
    /// </summary>
    [Fact]
    public async Task Neverness_IgnoresLaunchOptionsItDoesNotHave()
    {
        string root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));
        try
        {
            GameDescriptor descriptor = HottaGameMapping.GetDescriptors()[0];
            string exe = Path.Combine(root, descriptor.ExecutableName!);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");

            var catalog = new SimpleGameCatalogProvider(HottaGameMapping.ProviderId, HottaGameMapping.GetDescriptors);
            var settings = new FakeGameLaunchSettings { EnableDX11 = true, DisableDlss = true };
            var provider = new SimpleGameLaunchProvider(HottaGameMapping.ProviderId, catalog, settings);
            GameLaunchCommand command = await provider.CreateLaunchCommandAsync(
                descriptor.Key,
                new GameLaunchOptions { InstallPath = root },
                TestContext.Current.CancellationToken);

            Assert.DoesNotContain("-dx11", command.Arguments, StringComparison.Ordinal);
            Assert.DoesNotContain("-force-d3d11", command.Arguments, StringComparison.Ordinal);
            Assert.DoesNotContain("-slno", command.Arguments, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }


    /// <summary>
    /// 非米哈游游戏没有 GameBiz，使用 GameKey 的正规字符串作为存储键
    /// </summary>
    [Theory]
    [MemberData(nameof(Games))]
    public void Descriptor_UsesGameKeyAsSettingsKey(GameKey key, string exe, string processName, GameCapability capabilities)
    {
        _ = exe;
        _ = processName;
        _ = capabilities;
        GameDescriptor descriptor = AllDescriptors().First(x => x.Key == key);
        Assert.Null(descriptor.LegacyGameBiz);
        Assert.Equal(key.ToString(), descriptor.SettingsKey);
        Assert.Contains(":", descriptor.SettingsKey, StringComparison.Ordinal);
    }


    /// <summary>
    /// 米哈游游戏的存储键必须仍是旧的 GameBiz 字符串，否则用户既有配置会失效
    /// </summary>
    [Fact]
    public void HoYoDescriptors_KeepLegacyGameBizAsSettingsKey()
    {
        foreach (GameKey key in HoYoGameMapping.SupportedGameKeys)
        {
            GameDescriptor descriptor = new HoYoCatalogProvider().GetGame(key)!;
            Assert.Equal(HoYoGameMapping.ToGameBiz(key).Value, descriptor.SettingsKey);
            Assert.DoesNotContain(":", descriptor.SettingsKey, StringComparison.Ordinal);
        }
    }


    /// <summary>
    /// 拿不到描述对象的地方（例如读写启动设置）必须算出与描述对象相同的键，
    /// 否则非米哈游游戏的自定义启动参数等设置会被静默忽略。
    /// </summary>
    [Fact]
    public void ToSettingsKey_MatchesDescriptorSettingsKey()
    {
        foreach (GameDescriptor descriptor in AllDescriptors())
        {
            Assert.Equal(descriptor.SettingsKey, GameKeyResolver.ToSettingsKey(descriptor.Key));
        }
        foreach (GameKey key in HoYoGameMapping.SupportedGameKeys)
        {
            GameDescriptor descriptor = new HoYoCatalogProvider().GetGame(key)!;
            Assert.Equal(descriptor.SettingsKey, GameKeyResolver.ToSettingsKey(key));
        }
    }


    /// <summary>
    /// 存储键必须唯一，否则两款游戏会互相覆盖配置
    /// </summary>
    [Fact]
    public void SettingsKeys_AreUniqueAcrossProviders()
    {
        List<string> keys =
        [
            .. new HoYoCatalogProvider().GetGames().Select(x => x.SettingsKey),
            .. AllDescriptors().Select(x => x.SettingsKey),
        ];
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }


    [Theory]
    [MemberData(nameof(Games))]
    public void GameKeyResolver_RoundTripsSettingsKey(GameKey key, string exe, string processName, GameCapability capabilities)
    {
        _ = exe;
        _ = processName;
        _ = capabilities;
        GameDescriptor descriptor = AllDescriptors().First(x => x.Key == key);
        Assert.True(GameKeyResolver.TryResolve(descriptor.SettingsKey, out GameKey resolved));
        Assert.Equal(key, resolved);
    }


    [Fact]
    public void GameKeyResolver_StillResolvesLegacyGameBiz()
    {
        Assert.True(GameKeyResolver.TryResolve("hk4e_cn", out GameKey key));
        Assert.Equal(HoYoGameMapping.FromGameBiz(GameBiz.hk4e_cn), key);
    }


    [Fact]
    public void GameKeyResolver_ReturnsFalseForGarbage()
    {
        Assert.False(GameKeyResolver.TryResolve("", out _));
        Assert.False(GameKeyResolver.TryResolve((string?)null, out _));
        Assert.False(GameKeyResolver.TryResolve("nonsense", out _));
    }


    /// <summary>
    /// 三款游戏的截图目录：鸣潮在安装目录下，另外两款在用户的图片文件夹中
    /// </summary>
    [Fact]
    public void ScreenshotPaths_SupportBothRelativeAndAbsolute()
    {
        GameDescriptor wuwa = KuroGameMapping.GetDescriptors()[0];
        string relative = Assert.Single(wuwa.ScreenshotPaths);
        Assert.False(Path.IsPathFullyQualified(relative));

        foreach (GameDescriptor descriptor in new[] { HottaGameMapping.GetDescriptors()[0], GryphlineGameMapping.GetDescriptors()[0] })
        {
            string absolute = Assert.Single(descriptor.ScreenshotPaths);
            Assert.True(Path.IsPathFullyQualified(absolute));
        }
    }


    /// <summary>
    /// 通用的启动 Provider 能为这三款游戏构建出正确的启动命令
    /// </summary>
    [Fact]
    public async Task SimpleGameLaunchProvider_BuildsCommandForNeverness()
    {
        string root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));
        try
        {
            GameDescriptor descriptor = HottaGameMapping.GetDescriptors()[0];
            string exe = Path.Combine(root, descriptor.ExecutableName!);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");

            var catalog = new SimpleGameCatalogProvider(HottaGameMapping.ProviderId, HottaGameMapping.GetDescriptors);
            var provider = new SimpleGameLaunchProvider(HottaGameMapping.ProviderId, catalog, new FakeGameLaunchSettings());

            GameLaunchCommand command = await provider.CreateLaunchCommandAsync(
                descriptor.Key,
                new GameLaunchOptions { InstallPath = root },
                TestContext.Current.CancellationToken);

            Assert.Equal(exe, command.FileName);
            Assert.Equal("/launcher", command.Arguments);
            Assert.True(command.TrackByProcessName);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }


    [Fact]
    public async Task SimpleGameLaunchProvider_AppendsUserArgumentsAfterGameArguments()
    {
        string root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));
        try
        {
            GameDescriptor descriptor = HottaGameMapping.GetDescriptors()[0];
            string exe = Path.Combine(root, descriptor.ExecutableName!);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");

            var catalog = new SimpleGameCatalogProvider(HottaGameMapping.ProviderId, HottaGameMapping.GetDescriptors);
            var settings = new FakeGameLaunchSettings { StartArgument = "-custom", UsePopupWindow = true };
            var provider = new SimpleGameLaunchProvider(HottaGameMapping.ProviderId, catalog, settings);

            GameLaunchCommand command = await provider.CreateLaunchCommandAsync(
                descriptor.Key,
                new GameLaunchOptions { InstallPath = root },
                TestContext.Current.CancellationToken);

            // 游戏本身的参数在前，用户自定义的参数在后
            Assert.Equal("/launcher -custom -popupwindow", command.Arguments);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }


    [Fact]
    public void SimpleGameCatalogProvider_OnlyAnswersForItsOwnProvider()
    {
        var catalog = new SimpleGameCatalogProvider(KuroGameMapping.ProviderId, KuroGameMapping.GetDescriptors);
        Assert.NotNull(catalog.GetGame(KuroGameMapping.WutheringWavesGlobal));
        Assert.Null(catalog.GetGame(HottaGameMapping.NevernessToEvernessTaiwan));
        Assert.Null(catalog.GetGame(HoYoGameMapping.FromGameBiz(GameBiz.hk4e_cn)));
    }


    /// <summary>
    /// 三款游戏加入注册表后，米哈游游戏的清单不受影响
    /// </summary>
    [Fact]
    public void Registry_MergesAllProvidersWithoutAffectingHoYo()
    {
        var registry = new GameProviderRegistry(
        [
            new HoYoCatalogProvider(),
            new SimpleGameCatalogProvider(KuroGameMapping.ProviderId, KuroGameMapping.GetDescriptors),
            new SimpleGameCatalogProvider(HottaGameMapping.ProviderId, HottaGameMapping.GetDescriptors),
            new SimpleGameCatalogProvider(GryphlineGameMapping.ProviderId, GryphlineGameMapping.GetDescriptors),
        ], [], []);

        IReadOnlyList<GameDescriptor> games = registry.GetAllGames();
        Assert.Equal(HoYoGameMapping.SupportedGameKeys.Count + 3, games.Count);
        Assert.Equal(HoYoGameMapping.SupportedGameKeys.Count, games.Count(x => x.Key.IsProvider(GameProviderIds.HoYo)));
        Assert.NotNull(registry.GetGame(KuroGameMapping.WutheringWavesGlobal));
        Assert.NotNull(registry.GetGame(HoYoGameMapping.FromGameBiz(GameBiz.nap_bilibili)));
    }

}
