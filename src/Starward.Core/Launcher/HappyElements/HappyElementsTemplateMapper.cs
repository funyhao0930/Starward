using Starward.Core.HoYoPlay;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Starward.Core.Launcher.HappyElements;

/// <summary>
/// 把白银之城官方启动器缓存的模板换成应用统一使用的背景、横幅与资讯。
/// <para/>
/// 单独放一层是因为这段映射不依赖 IO，值得单独测。
/// </summary>
public static class HappyElementsTemplateMapper
{

    /// <summary>
    /// 放进 Starward 背景缓存目录时的文件名前缀，避免与其他游戏的文件撞名
    /// </summary>
    private const string CachePrefix = "happyelements_";


    /// <summary>
    /// 启动器没有的语言改用英文，官方模板每一项都有 en_US
    /// </summary>
    public const string FallbackLanguage = "en_US";


    /// <summary>
    /// 资讯的日期按 UTC+8 显示：官方都是按北京时间上架的（如 10:00），按本机时区算可能差一天
    /// </summary>
    private static readonly TimeSpan PublishTimeOffset = TimeSpan.FromHours(8);


    /// <summary>
    /// 底部色带最多占整张图的比例。
    /// 启动器的大图底部留了一条约 110px（1440 高的 7.7%）纯色带给它自己的按钮栏，再高就不像是这种色带了。
    /// </summary>
    private const double MaxBottomBandRatio = 0.12;

    /// <summary>
    /// 同一行里各通道的最大差，在这之内就算纯色。
    /// 实测 2560×1440 的大图在色带上缘有 7 行 JPEG 杂色，通道差最多 24；再往上一行就是画面，差在 95 以上。
    /// </summary>
    private const int FlatRowTolerance = 32;

    /// <summary>
    /// 一行的平均色与最后一行相差多少以内才算同一条色带。实测杂色行与底色相差不到 10。
    /// </summary>
    private const int BandColorTolerance = 24;


    /// <summary>
    /// 从一项的各语言内容里挑一份：先挑启动器当前的语言，没有就英文，再没有就随便一份
    /// </summary>
    public static T? PickLanguage<T>(HappyElementsTemplateSlot<T>? slot, string? language) where T : class
    {
        Dictionary<string, T>? langs = slot?.Langs;
        if (langs is null || langs.Count == 0)
        {
            return null;
        }
        if (!string.IsNullOrWhiteSpace(language))
        {
            // 注册表里是 zh_TW，也容许 zh-TW 的写法
            string normalized = language.Trim().Replace('-', '_');
            foreach ((string key, T value) in langs)
            {
                if (string.Equals(key, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return value;
                }
            }
        }
        if (langs.TryGetValue(FallbackLanguage, out T? fallback))
        {
            return fallback;
        }
        return langs.Values.FirstOrDefault();
    }


    /// <summary>
    /// 这一项现在是否上架
    /// </summary>
    public static bool IsActive<T>(HappyElementsTemplateSlot<T> slot, DateTimeOffset now) where T : class
    {
        long ms = now.ToUnixTimeMilliseconds();
        return (slot.StartTime is not long start || start <= ms)
            && (slot.EndTime is not long end || end <= 0 || ms < end);
    }


    /// <summary>
    /// 挑出首页大图，没有可用的图时返回 null。
    /// <para/>
    /// 上架中的优先，按 sort 再按上架时间新的在前；全都过期时退而用最新的那张，
    /// 总比没有背景好（启动器自己也是一直显示最后下载的那张）。
    /// </summary>
    public static HappyElementsTemplateAsset? SelectBackground(HappyElementsLauncherTemplate? template, string? language, DateTimeOffset now)
    {
        List<HappyElementsTemplateSlot<HappyElementsTemplateAsset>> slots = template?.Modules?.MainThumbnail?
            .Where(x => PickLanguage(x, language) is HappyElementsTemplateAsset asset && HasSource(asset))
            .ToList() ?? [];
        HappyElementsTemplateSlot<HappyElementsTemplateAsset>? slot =
            slots.Where(x => IsActive(x, now)).OrderBy(x => x.Sort).ThenByDescending(x => x.StartTime ?? 0).FirstOrDefault()
            ?? slots.OrderByDescending(x => x.StartTime ?? 0).ThenByDescending(x => x.EndTime ?? 0).FirstOrDefault();
        return slot is null ? null : PickLanguage(slot, language);
    }


    /// <summary>
    /// 大图在 Starward 缓存里的文件名，拿不到时返回 null。
    /// <para/>
    /// 官方文件名带中文（如 <c>OB启动器底图-2560X1440_CHT.jpg</c>），改用内容的 md5，
    /// 没有 md5 才用地址算一个。一律存成 jpg，因为显示前会先裁掉底部的色带再重新编码。
    /// </summary>
    public static string? GetBackgroundCacheName(HappyElementsTemplateAsset? asset)
    {
        if (asset is null || !HasSource(asset))
        {
            return null;
        }
        string id = IsHex(asset.Md5) ? asset.Md5!.ToLowerInvariant() : HashOf(asset.Cdn ?? asset.Local!);
        return $"{CachePrefix}{id}.jpg";
    }


    /// <summary>
    /// 换成统一的背景，缓存文件名为空时返回 null
    /// </summary>
    public static GameBackground? ToGameBackground(string? cacheName)
    {
        if (string.IsNullOrWhiteSpace(cacheName))
        {
            return null;
        }
        return new GameBackground
        {
            // 缓存文件名由内容的 md5 算出，图换了它就换，拿它当 ID 足够让上层判断「换了没有」
            Id = Path.GetFileNameWithoutExtension(cacheName),
            Type = GameBackground.BACKGROUND_TYPE_UNSPECIFIED,
            Background = new GameImage { Url = cacheName },
        };
    }


    /// <summary>
    /// 底部纯色带的高度，没有时返回 0。
    /// <para/>
    /// 启动器的大图在底部留了一条纯色带，给它自己的按钮栏垫底，在 Starward 里只是一条突兀的暗边。
    /// 从最后一行往上找，整行都是同一个颜色、而且与最后一行颜色相近的就算色带。
    /// </summary>
    /// <param name="bgra">逐行排列的 BGRA8 像素，每像素 4 字节</param>
    public static int GetBottomBandHeight(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4)
        {
            return 0;
        }
        int step = Math.Max(1, width / 160);
        int baseIndex = ((height - 1) * width) * 4;
        byte b0 = bgra[baseIndex], g0 = bgra[baseIndex + 1], r0 = bgra[baseIndex + 2];
        int maxBand = (int)(height * MaxBottomBandRatio);
        int band = 0;
        for (int y = height - 1; y >= 0 && band <= maxBand; y--)
        {
            int minB = 255, minG = 255, minR = 255, maxB = 0, maxG = 0, maxR = 0;
            for (int x = 0; x < width; x += step)
            {
                int i = (y * width + x) * 4;
                minB = Math.Min(minB, bgra[i]); maxB = Math.Max(maxB, bgra[i]);
                minG = Math.Min(minG, bgra[i + 1]); maxG = Math.Max(maxG, bgra[i + 1]);
                minR = Math.Min(minR, bgra[i + 2]); maxR = Math.Max(maxR, bgra[i + 2]);
            }
            bool flat = maxB - minB <= FlatRowTolerance && maxG - minG <= FlatRowTolerance && maxR - minR <= FlatRowTolerance;
            bool sameColor = Math.Abs((minB + maxB) / 2 - b0) <= BandColorTolerance
                          && Math.Abs((minG + maxG) / 2 - g0) <= BandColorTolerance
                          && Math.Abs((minR + maxR) / 2 - r0) <= BandColorTolerance;
            if (!flat || !sameColor)
            {
                break;
            }
            band++;
        }
        // 色带太高说明整张图的下半本来就是一片纯色，不是启动器留的边，不裁
        return band > maxBand ? 0 : band;
    }


    /// <summary>
    /// 换成统一的横幅与资讯，没有可用内容时返回 null。
    /// <para/>
    /// 横幅是首页轮播的小图；资讯分「公告」与「活动」两类，与官方启动器的两个分页对应。
    /// 都按上下架时间筛：公测前的预约公告会在开服当天下架。
    /// </summary>
    public static GameContent? ToGameContent(HappyElementsLauncherTemplate? template, string? language, DateTimeOffset now)
    {
        HappyElementsTemplateModules? modules = template?.Modules;
        if (modules is null)
        {
            return null;
        }

        var banners = new List<GameBanner>();
        foreach (var slot in Ordered(modules.Carousel, now))
        {
            HappyElementsTemplateImage? image = PickLanguage(slot, language)?.Image;
            if (string.IsNullOrWhiteSpace(image?.Cdn))
            {
                continue;
            }
            banners.Add(new GameBanner
            {
                Id = slot.SlotId.ToString(CultureInfo.InvariantCulture),
                Image = new GameImage
                {
                    Url = image.Cdn,
                    Link = image.Link ?? "",
                },
            });
        }

        var posts = new List<GamePost>();
        AddPosts(posts, modules.Announcements, GamePostType.POST_TYPE_ANNOUNCE, language, now);
        AddPosts(posts, modules.Activities, GamePostType.POST_TYPE_ACTIVITY, language, now);

        if (banners.Count == 0 && posts.Count == 0)
        {
            return null;
        }
        return new GameContent
        {
            Banners = banners,
            Posts = posts,
            SocialMediaList = [],
        };
    }


    private static void AddPosts(List<GamePost> posts, List<HappyElementsTemplateSlot<HappyElementsTemplateText>>? slots, string type, string? language, DateTimeOffset now)
    {
        foreach (var slot in Ordered(slots, now))
        {
            HappyElementsTemplateText? text = PickLanguage(slot, language);
            if (string.IsNullOrWhiteSpace(text?.Content) || string.IsNullOrWhiteSpace(text.Link))
            {
                continue;
            }
            posts.Add(new GamePost
            {
                Id = slot.SlotId.ToString(CultureInfo.InvariantCulture),
                Type = type,
                Title = text.Content.Trim(),
                Link = text.Link.Trim(),
                Date = slot.StartTime is long start && start > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(start).ToOffset(PublishTimeOffset).ToString("MM/dd", CultureInfo.InvariantCulture)
                    : "",
            });
        }
    }


    /// <summary>
    /// 上架中的项，按 sort 再按上架时间新的在前，与官方启动器的顺序一致
    /// </summary>
    private static IEnumerable<HappyElementsTemplateSlot<T>> Ordered<T>(List<HappyElementsTemplateSlot<T>>? slots, DateTimeOffset now) where T : class
    {
        return (slots ?? []).Where(x => IsActive(x, now)).OrderBy(x => x.Sort).ThenByDescending(x => x.StartTime ?? 0);
    }


    private static bool HasSource(HappyElementsTemplateAsset asset) => !string.IsNullOrWhiteSpace(asset.Cdn) || !string.IsNullOrWhiteSpace(asset.Local);


    private static bool IsHex(string? text) => !string.IsNullOrEmpty(text) && text.Length is >= 16 and <= 64 && text.All(Uri.IsHexDigit);


    private static string HashOf(string text) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));

}
