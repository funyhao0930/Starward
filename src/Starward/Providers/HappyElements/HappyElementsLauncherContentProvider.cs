using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Starward.Core.Games;
using Starward.Core.Games.HappyElements;
using Starward.Core.HoYoPlay;
using Starward.Core.Launcher.HappyElements;
using Starward.Features.GameLauncher;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Providers.HappyElements;

/// <summary>
/// 白银之城启动页的横幅与资讯，与背景同样来自官方启动器缓存的模板，
/// 解析见 <see cref="HappyElementsTemplateMapper"/>。
/// <para/>
/// 模板只有在官方启动器打开过之后才是新的；它不开，这里显示的就是上次打开时的内容，
/// 已经下架的项会按时间筛掉。
/// </summary>
internal class HappyElementsLauncherContentProvider : IGameLauncherContentProvider
{

    private readonly ILogger<HappyElementsLauncherContentProvider> _logger;

    private readonly IMemoryCache _memoryCache;


    public HappyElementsLauncherContentProvider(ILogger<HappyElementsLauncherContentProvider> logger, IMemoryCache memoryCache)
    {
        _logger = logger;
        _memoryCache = memoryCache;
    }


    public string ProviderId => HappyElementsGameMapping.ProviderId;


    public bool Supports(GameKey key) => key == HappyElementsGameMapping.SilverPalaceGlobal;


    public async Task<GameContent?> GetContentAsync(GameKey key, CancellationToken cancellationToken = default)
    {
        if (!Supports(key))
        {
            return null;
        }
        string cacheKey = $"{nameof(HappyElementsLauncherContentProvider)}_{key}";
        if (_memoryCache.TryGetValue(cacheKey, out GameContent? cached) && cached is not null)
        {
            return cached;
        }
        try
        {
            HappyElementsLauncherTemplate? template = await HappyElementsLauncherTemplateReader.ReadAsync(cancellationToken);
            GameContent? content = HappyElementsTemplateMapper.ToGameContent(template, HappyElementsDiscoveryProvider.GetLauncherLanguage(), DateTimeOffset.Now);
            if (content is not null)
            {
                _memoryCache.Set(cacheKey, content, TimeSpan.FromMinutes(1));
            }
            return content;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Get Silver Palace launcher content");
            return null;
        }
    }

}
