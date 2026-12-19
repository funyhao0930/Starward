using Starward.Core.Games;
using Starward.Core.Games.HappyElements;
using Starward.Core.HoYoPlay;
using Starward.Core.Launcher.HappyElements;
using Starward.Core.Tests.Games.Fakes;
using Xunit;

namespace Starward.Core.Tests.Games;

/// <summary>
/// 白银之城。全部离线：manifest.json 是照官方启动器缓存的真实内容删减手写的，链接换成了假值。
/// </summary>
public class HappyElementsGameTests
{

    /// <summary>
    /// 2026-12-12 12:00（UTC+8），公测前两天
    /// </summary>
    private static readonly DateTimeOffset BeforeLaunch = new(2026, 12, 12, 12, 0, 0, TimeSpan.FromHours(8));

    /// <summary>
    /// 2026-12-20 12:00（UTC+8），公测后
    /// </summary>
    private static readonly DateTimeOffset AfterLaunch = new(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));


    /// <summary>
    /// 时间都是官方的值：1797213600000 是 2026-12-14 10:00（UTC+8），1797217200000 是同一天 11:00
    /// </summary>
    private const string ManifestJson = """
        {
            "modules": {
                "active": [
                    {
                        "endTime": 1802807999000,
                        "langs": {
                            "en_US": { "content": "Exploration Event", "link": "https://example.invalid/en-us/newsDetail?id=278" },
                            "zh_TW": { "content": "探索活動", "link": "https://example.invalid/zh-tw/newsDetail?id=279" }
                        },
                        "slotId": 57,
                        "sort": 0,
                        "startTime": 1797213600000
                    }
                ],
                "announcements": [
                    {
                        "endTime": 1797217200000,
                        "langs": {
                            "en_US": { "content": "Pre-registration", "link": "https://example.invalid/en-us/newsDetail?id=242" },
                            "zh_TW": { "content": "預約開啟", "link": "https://example.invalid/zh-tw/newsDetail?id=243" }
                        },
                        "slotId": 59,
                        "sort": 0
                    },
                    {
                        "endTime": 1799035199000,
                        "langs": {
                            "en_US": { "content": "Maintenance Notice", "link": "https://example.invalid/en-us/newsDetail?id=254" },
                            "zh_TW": { "content": "維護公告", "link": "https://example.invalid/zh-tw/newsDetail?id=255" }
                        },
                        "slotId": 60,
                        "sort": 0,
                        "startTime": 1797213600000
                    }
                ],
                "carousel": [
                    {
                        "endTime": 1797217200000,
                        "langs": {
                            "zh_TW": { "image": { "cdn": "https://example.invalid/lch/a/440x220_CHT.jpg", "link": "https://example.invalid/zh-tw/newsDetail?id=243", "local": "localization/zh_TW/assets/carousel/440x220_CHT.jpg", "md5": "c69ef73ae23d02105ff6d9a260c6bcde" } }
                        },
                        "slotId": 62,
                        "sort": 0
                    },
                    {
                        "endTime": 1799035199000,
                        "langs": {
                            "zh_TW": { "image": { "cdn": "https://example.invalid/lch/b/灰姑娘卡池配图_游戏内_440×220_CHT.png", "link": "https://example.invalid/zh-tw/newsDetail?id=255", "local": "localization/zh_TW/assets/carousel/灰姑娘卡池配图_游戏内_440×220_CHT.png", "md5": "e7553bec40a1f6989aa5b5fab7697aeb" } }
                        },
                        "slotId": 63,
                        "sort": 0,
                        "startTime": 1797213600000
                    }
                ],
                "mainThumbnail": [
                    {
                        "endTime": 1800827940000,
                        "langs": {
                            "en_US": { "cdn": "https://example.invalid/lch/c/OB启动器底图-2560X1440_EN.jpg", "local": "localization/en_US/assets/OB启动器底图-2560X1440_EN.jpg", "md5": "3133ee29fe911551a81fed824d6bb7a8" },
                            "zh_TW": { "cdn": "https://example.invalid/lch/c/OB启动器底图-2560X1440_CHT.jpg", "local": "localization/zh_TW/assets/OB启动器底图-2560X1440_CHT.jpg", "md5": "89315a2adcf662b36b12ef699c046643" }
                        },
                        "slotId": 68,
                        "sort": 0
                    }
                ]
            },
            "schemaVersion": 2,
            "templateId": 5,
            "version": "v20261210003"
        }
        """;


    /// <summary>
    /// 记录游玩时间时，官方启动器开着就继续等游戏进程。
    /// 要盯的是真正的启动器，不是开始菜单捷径指向的引导程序 Launcher.exe。
    /// </summary>
    [Fact]
    public void Descriptor_WaitsWhileTheRealLauncherIsOpen()
    {
        GameDescriptor descriptor = HappyElementsGameMapping.GetDescriptors()[0];
        Assert.Equal("SilverPalaceLauncherGlobal", descriptor.LauncherProcessName);
        Assert.NotEqual(Path.GetFileNameWithoutExtension(HappyElementsGameMapping.LauncherExecutableName), descriptor.LauncherProcessName);
    }


    [Fact]
    public void ParseVersion_ReadsTheGamePackageVersionFile()
    {
        Assert.Equal(new Version(1, 0, 0, 0), HappyElementsGameMapping.ParseVersion("version: 1.0.0.0\n"));
        Assert.Equal(new Version(1, 0, 2, 3), HappyElementsGameMapping.ParseVersion("\uFEFFVersion=1.0.2.3"));
        // 热更后的 Saved\Version\Version.txt 只有版本号本身
        Assert.Equal(new Version(1, 0, 0, 17), HappyElementsGameMapping.ParseVersion("1.0.0.17"));
        Assert.Null(HappyElementsGameMapping.ParseVersion(""));
        Assert.Null(HappyElementsGameMapping.ParseVersion("build: abc"));
        Assert.Null(HappyElementsGameMapping.ParseVersion("0"));
    }


    /// <summary>
    /// 热更不会改底包的 version.txt：公测包热更到 1.0.0.17 后它仍是 1.0.0.0
    /// </summary>
    [Fact]
    public void ResolveLocalVersion_PrefersTheHotfixVersion()
    {
        Assert.Equal(new Version(1, 0, 0, 17), HappyElementsGameMapping.ResolveLocalVersion("1.0.0.17", "version: 1.0.0.0"));
        // 还没跑过游戏，没有热更版本
        Assert.Equal(new Version(1, 0, 0, 0), HappyElementsGameMapping.ResolveLocalVersion(null, "version: 1.0.0.0"));
        Assert.Equal(new Version(1, 0, 0, 0), HappyElementsGameMapping.ResolveLocalVersion("", "version: 1.0.0.0"));
        Assert.Null(HappyElementsGameMapping.ResolveLocalVersion(null, null));
    }


    [Fact]
    public void GameUserSettings_LiveInTheGameFolder()
    {
        Assert.Equal(@"E:\Games\Silver Palace\SilverPalace\Saved\Config\WindowsClient\GameUserSettings.ini",
                     HappyElementsGameMapping.GetGameUserSettingsPath(@"E:\Games\Silver Palace"));
        Assert.Null(HappyElementsGameMapping.GetGameUserSettingsPath(null));
    }


    /// <summary>
    /// 游戏目录可以在启动器里另选，以启动器记下的为准。第二行是校验值，不解析。
    /// </summary>
    [Fact]
    public void ParseInstallBindingPath_ReadsTheFirstLineOnly()
    {
        const string text = "[{\"SilverPalacerPath\":\"E:\\\\Games\\\\Silver Palace\",\"version\":1}]\ne6e5425a6f21bb83d20d5e15e76d319f2abd7af3a65ea485409ac162b56d1daf";
        Assert.Equal(@"E:\Games\Silver Palace", HappyElementsGameMapping.ParseInstallBindingPath(text));
        Assert.Null(HappyElementsGameMapping.ParseInstallBindingPath("[{\"version\":1}]"));
        Assert.Null(HappyElementsGameMapping.ParseInstallBindingPath("not json"));
        Assert.Null(HappyElementsGameMapping.ParseInstallBindingPath(null));
    }


    /// <summary>
    /// 游戏要官方启动器当场发的一次性 -Key，直接开会自己退出，所以打开的是官方启动器，
    /// 再按 Shipping 进程名追踪；用户自定义的参数官方启动器不会转给游戏
    /// </summary>
    [Fact]
    public async Task Launch_OpensTheOfficialLauncherAndTracksTheShippingProcess()
    {
        string root = Path.Combine(Path.GetTempPath(), "StarwardTests", Guid.NewGuid().ToString("N"));
        try
        {
            GameDescriptor descriptor = HappyElementsGameMapping.GetDescriptors()[0];
            string game = Path.Combine(root, "Silver Palace");
            Directory.CreateDirectory(game);
            File.WriteAllText(Path.Combine(game, descriptor.ExecutableName!), "");
            string launcher = Path.Combine(root, "Launcher.exe");
            File.WriteAllText(launcher, "");

            var catalog = new SimpleGameCatalogProvider(HappyElementsGameMapping.ProviderId, HappyElementsGameMapping.GetDescriptors);
            var provider = new HappyElementsGameLaunchProvider(catalog, new FakeGameLaunchSettings(), () => launcher);
            GameLaunchCommand command = await provider.CreateLaunchCommandAsync(
                descriptor.Key,
                new GameLaunchOptions { InstallPath = game },
                TestContext.Current.CancellationToken);

            Assert.Equal(launcher, command.FileName);
            Assert.Equal("--from-startmenu", command.Arguments);
            Assert.Equal(root, command.WorkingDirectory);
            Assert.True(command.TrackByProcessName);
            Assert.Equal("SilverPalaceClient-Win64-Shipping", descriptor.ProcessNameWithoutExtension);
            Assert.True(descriptor.ProcessStartTimeout >= TimeSpan.FromMinutes(5));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }


    /// <summary>
    /// 找不到官方启动器时直接报错，不退回直接启动：那样游戏一定会自己退出
    /// </summary>
    [Fact]
    public async Task Launch_WithoutTheOfficialLauncher_Fails()
    {
        var catalog = new SimpleGameCatalogProvider(HappyElementsGameMapping.ProviderId, HappyElementsGameMapping.GetDescriptors);
        var provider = new HappyElementsGameLaunchProvider(catalog, new FakeGameLaunchSettings(), () => null);
        await Assert.ThrowsAsync<FileNotFoundException>(async () => await provider.CreateLaunchCommandAsync(
            HappyElementsGameMapping.SilverPalaceGlobal,
            new GameLaunchOptions { InstallPath = Path.GetTempPath() },
            TestContext.Current.CancellationToken));
    }


    [Fact]
    public void SelectBackground_PicksTheLauncherLanguage()
    {
        HappyElementsLauncherTemplate? template = HappyElementsLauncherTemplate.Parse(ManifestJson);
        Assert.Equal("v20261210003", template?.Version);

        HappyElementsTemplateAsset? zh = HappyElementsTemplateMapper.SelectBackground(template, "zh_TW", BeforeLaunch);
        Assert.Equal("localization/zh_TW/assets/OB启动器底图-2560X1440_CHT.jpg", zh?.Local);

        // 也容许 zh-TW 的写法
        Assert.Same(zh, HappyElementsTemplateMapper.SelectBackground(template, "zh-tw", BeforeLaunch));

        // 模板没有的语言改用英文
        Assert.Equal("3133ee29fe911551a81fed824d6bb7a8", HappyElementsTemplateMapper.SelectBackground(template, "ko_KR", BeforeLaunch)?.Md5);
        Assert.Equal("3133ee29fe911551a81fed824d6bb7a8", HappyElementsTemplateMapper.SelectBackground(template, null, BeforeLaunch)?.Md5);
    }


    /// <summary>
    /// 大图全都过期时退而用最新的那张，总比没有背景好
    /// </summary>
    [Fact]
    public void SelectBackground_FallsBackToTheNewestWhenAllExpired()
    {
        HappyElementsLauncherTemplate? template = HappyElementsLauncherTemplate.Parse(ManifestJson);
        DateTimeOffset longAfter = new(2027, 12, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal("89315a2adcf662b36b12ef699c046643", HappyElementsTemplateMapper.SelectBackground(template, "zh_TW", longAfter)?.Md5);
    }


    /// <summary>
    /// 缓存文件名用内容的 md5，避开官方文件名里的中文；重新编码成 jpg
    /// </summary>
    [Fact]
    public void Background_UsesMd5AsCacheNameAndId()
    {
        HappyElementsLauncherTemplate? template = HappyElementsLauncherTemplate.Parse(ManifestJson);
        string? name = HappyElementsTemplateMapper.GetBackgroundCacheName(HappyElementsTemplateMapper.SelectBackground(template, "zh_TW", BeforeLaunch));
        Assert.Equal("happyelements_89315a2adcf662b36b12ef699c046643.jpg", name);

        GameBackground? background = HappyElementsTemplateMapper.ToGameBackground(name);
        Assert.Equal("happyelements_89315a2adcf662b36b12ef699c046643", background?.Id);
        Assert.Equal(name, background?.Background.Url);

        // 没有 md5 时用地址算一个，换了地址名字也跟着换
        string? a = HappyElementsTemplateMapper.GetBackgroundCacheName(new HappyElementsTemplateAsset { Cdn = "https://example.invalid/a.jpg" });
        string? b = HappyElementsTemplateMapper.GetBackgroundCacheName(new HappyElementsTemplateAsset { Cdn = "https://example.invalid/b.jpg" });
        Assert.StartsWith("happyelements_", a);
        Assert.NotEqual(a, b);
        Assert.Null(HappyElementsTemplateMapper.GetBackgroundCacheName(new HappyElementsTemplateAsset()));
        Assert.Null(HappyElementsTemplateMapper.ToGameBackground(null));
    }


    /// <summary>
    /// 公测前：预约公告与预约横幅还在，开服后的活动还没上架
    /// </summary>
    [Fact]
    public void ToGameContent_BeforeLaunch_ShowsPreRegistrationOnly()
    {
        GameContent? content = HappyElementsTemplateMapper.ToGameContent(HappyElementsLauncherTemplate.Parse(ManifestJson), "zh_TW", BeforeLaunch);
        Assert.NotNull(content);
        GameBanner banner = Assert.Single(content.Banners);
        Assert.Equal("62", banner.Id);
        Assert.Equal("https://example.invalid/lch/a/440x220_CHT.jpg", banner.Image.Url);
        Assert.Equal("https://example.invalid/zh-tw/newsDetail?id=243", banner.Image.Link);
        GamePost post = Assert.Single(content.Posts);
        Assert.Equal("預約開啟", post.Title);
        Assert.Equal(GamePostType.POST_TYPE_ANNOUNCE, post.Type);
        Assert.Equal("", post.Date);
        Assert.Empty(content.SocialMediaList);
    }


    /// <summary>
    /// 公测后：预约的那批下架，换成开服的公告与活动；日期按 UTC+8 显示上架日
    /// </summary>
    [Fact]
    public void ToGameContent_AfterLaunch_ShowsAnnouncementsThenActivities()
    {
        GameContent? content = HappyElementsTemplateMapper.ToGameContent(HappyElementsLauncherTemplate.Parse(ManifestJson), "zh_TW", AfterLaunch);
        Assert.NotNull(content);
        Assert.Equal(["63"], content.Banners.Select(x => x.Id));
        Assert.Collection(content.Posts,
            x =>
            {
                Assert.Equal("維護公告", x.Title);
                Assert.Equal(GamePostType.POST_TYPE_ANNOUNCE, x.Type);
                Assert.Equal("12/14", x.Date);
            },
            x =>
            {
                Assert.Equal("探索活動", x.Title);
                Assert.Equal(GamePostType.POST_TYPE_ACTIVITY, x.Type);
                Assert.Equal("https://example.invalid/zh-tw/newsDetail?id=279", x.Link);
            });

        // 只有繁中的横幅在英文环境下照样用繁中那份；资讯有英文就用英文
        GameContent? en = HappyElementsTemplateMapper.ToGameContent(HappyElementsLauncherTemplate.Parse(ManifestJson), "en_US", AfterLaunch);
        Assert.Equal(["63"], en!.Banners.Select(x => x.Id));
        Assert.Equal(["Maintenance Notice", "Exploration Event"], en.Posts.Select(x => x.Title));
    }


    [Fact]
    public void ToGameContent_ReturnsNullWithoutTemplate()
    {
        Assert.Null(HappyElementsTemplateMapper.ToGameContent(null, "zh_TW", BeforeLaunch));
        Assert.Null(HappyElementsLauncherTemplate.Parse("{"));
        Assert.Null(HappyElementsTemplateMapper.ToGameContent(HappyElementsLauncherTemplate.Parse("{}"), "zh_TW", BeforeLaunch));
    }


    /// <summary>
    /// 启动器大图底部留了一条纯色带（1440 高时约 111 行），色带上缘有一两行 JPEG 杂色
    /// </summary>
    [Fact]
    public void GetBottomBandHeight_FindsTheLauncherBand()
    {
        const int width = 320, height = 180, band = 14;
        byte[] pixels = MakeImage(width, height, (x, y) =>
        {
            if (y >= height - band)
            {
                // 色带：(17,19,31) 附近，最上面一行带点杂色
                int noise = y == height - band ? (x % 7) : 0;
                return ((byte)(31 + noise), (byte)(19 + noise), (byte)(17 + noise));
            }
            // 画面：每一行都有明显的明暗变化
            return ((byte)(x % 256), (byte)((x * 3 + y) % 256), (byte)((x * 5) % 256));
        });
        Assert.Equal(band, HappyElementsTemplateMapper.GetBottomBandHeight(pixels, width, height));
    }


    [Fact]
    public void GetBottomBandHeight_LeavesOrdinaryImagesAlone()
    {
        const int width = 320, height = 180;
        // 没有色带
        byte[] busy = MakeImage(width, height, (x, y) => ((byte)(x % 256), (byte)(y % 256), (byte)((x + y) % 256)));
        Assert.Equal(0, HappyElementsTemplateMapper.GetBottomBandHeight(busy, width, height));
        // 下半整片都是纯色，不像是启动器留的边
        byte[] half = MakeImage(width, height, (x, y) => y > height / 2 ? ((byte)40, (byte)40, (byte)40) : ((byte)(x % 256), (byte)y, (byte)0));
        Assert.Equal(0, HappyElementsTemplateMapper.GetBottomBandHeight(half, width, height));
        Assert.Equal(0, HappyElementsTemplateMapper.GetBottomBandHeight([], 0, 0));
    }


    private static byte[] MakeImage(int width, int height, Func<int, int, (byte B, byte G, byte R)> color)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                (byte b, byte g, byte r) = color(x, y);
                int i = (y * width + x) * 4;
                pixels[i] = b;
                pixels[i + 1] = g;
                pixels[i + 2] = r;
                pixels[i + 3] = 255;
            }
        }
        return pixels;
    }

}
