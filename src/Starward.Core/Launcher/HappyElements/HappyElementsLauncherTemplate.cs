using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starward.Core.Launcher.HappyElements;

/// <summary>
/// 白银之城官方启动器缓存的首页模板，位于 <c>%APPDATA%\SilverPalaceLauncherGlobal\template\manifest.json</c>。
/// <para/>
/// 启动器每次打开都会经加密的接口 <c>/api/v2/template/getCurrentVersionV2</c> 问当期模板，
/// 再从 <c>sdk-static.elementagames.com/launch/template-v2-zip/…zip</c> 下载、解压到这个目录。
/// 模板里每一项都有各语言的版本：
/// <code>
/// {
///   "modules": {
///     "mainThumbnail": [ { "startTime": …, "endTime": …, "langs": { "zh_TW": { "cdn": "https://…jpg", "local": "localization/zh_TW/assets/…jpg", "md5": "…" } } } ],
///     "carousel":      [ { …, "langs": { "zh_TW": { "image": { "cdn": …, "local": …, "link": "https://…/newsDetail?id=243" } } } } ],
///     "announcements": [ { …, "langs": { "zh_TW": { "content": "标题", "link": "https://…" } } } ],
///     "active":        [ 同上 ]
///   }
/// }
/// </code>
/// 时间是毫秒级的 Unix 时间。<c>local</c> 相对于模板目录，<c>cdn</c> 是不需要签名的公开地址。
/// </summary>
public class HappyElementsLauncherTemplate
{

    /// <summary>
    /// 模板目录，相对于官方启动器的数据目录
    /// </summary>
    public const string FolderName = "template";

    /// <summary>
    /// 模板清单，相对于模板目录
    /// </summary>
    public const string ManifestFileName = "manifest.json";


    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("modules")]
    public HappyElementsTemplateModules? Modules { get; set; }


    /// <summary>
    /// 解析 manifest.json，内容不对时返回 null
    /// </summary>
    public static HappyElementsLauncherTemplate? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize(json, HappyElementsLauncherJsonContext.Default.HappyElementsLauncherTemplate);
        }
        catch (JsonException)
        {
            return null;
        }
    }

}


public class HappyElementsTemplateModules
{

    /// <summary>
    /// 首页大图
    /// </summary>
    [JsonPropertyName("mainThumbnail")]
    public List<HappyElementsTemplateSlot<HappyElementsTemplateAsset>>? MainThumbnail { get; set; }

    /// <summary>
    /// 首页轮播的小图（440×220）
    /// </summary>
    [JsonPropertyName("carousel")]
    public List<HappyElementsTemplateSlot<HappyElementsTemplateCarousel>>? Carousel { get; set; }

    /// <summary>
    /// 「公告」分页的文字链接
    /// </summary>
    [JsonPropertyName("announcements")]
    public List<HappyElementsTemplateSlot<HappyElementsTemplateText>>? Announcements { get; set; }

    /// <summary>
    /// 「活动」分页的文字链接
    /// </summary>
    [JsonPropertyName("active")]
    public List<HappyElementsTemplateSlot<HappyElementsTemplateText>>? Activities { get; set; }

}


/// <summary>
/// 模板里的一项，按语言各有一份内容
/// </summary>
public class HappyElementsTemplateSlot<T> where T : class
{

    [JsonPropertyName("slotId")]
    public long SlotId { get; set; }

    [JsonPropertyName("sort")]
    public int Sort { get; set; }

    /// <summary>
    /// 上架时间，毫秒级 Unix 时间；没有这个字段表示一开始就上架
    /// </summary>
    [JsonPropertyName("startTime")]
    public long? StartTime { get; set; }

    /// <summary>
    /// 下架时间，毫秒级 Unix 时间；没有这个字段表示不下架
    /// </summary>
    [JsonPropertyName("endTime")]
    public long? EndTime { get; set; }

    [JsonPropertyName("langs")]
    public Dictionary<string, T>? Langs { get; set; }

}


/// <summary>
/// 模板里的一个文件
/// </summary>
public class HappyElementsTemplateAsset
{

    [JsonPropertyName("cdn")]
    public string? Cdn { get; set; }

    /// <summary>
    /// 相对于模板目录，分隔符是 /
    /// </summary>
    [JsonPropertyName("local")]
    public string? Local { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

}


public class HappyElementsTemplateCarousel
{

    [JsonPropertyName("image")]
    public HappyElementsTemplateImage? Image { get; set; }

}


public class HappyElementsTemplateImage : HappyElementsTemplateAsset
{

    /// <summary>
    /// 点下去打开的网页
    /// </summary>
    [JsonPropertyName("link")]
    public string? Link { get; set; }

}


public class HappyElementsTemplateText
{

    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("link")]
    public string? Link { get; set; }

}


[JsonSerializable(typeof(HappyElementsLauncherTemplate))]
internal partial class HappyElementsLauncherJsonContext : JsonSerializerContext
{

}
