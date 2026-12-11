using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Starward.Core.Games;
using Starward.Core.Games.HappyElements;
using Starward.Core.HoYoPlay;
using Starward.Core.Launcher.HappyElements;
using Starward.Features.Background;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Starward.Providers.HappyElements;

/// <summary>
/// 白银之城的首页背景，来自官方启动器缓存的模板 <c>%APPDATA%\SilverPalaceLauncherGlobal\template\manifest.json</c>。
/// <para/>
/// 官方启动器问当期模板的接口是加密的，这份缓存记着各语言大图的本机文件与 CDN 地址，是不必签名的来源。
/// 按启动器当前的语言挑图（大图上印着当地语言的标语），复制进 Starward 的背景缓存前裁掉底部的纯色带：
/// 那是启动器给自己的按钮栏垫的底，在 Starward 里只是一条暗边。本机文件不在时才从 CDN 下载。
/// </summary>
internal class HappyElementsBackgroundProvider : IGameBackgroundProvider
{

    private readonly HttpClient _httpClient;

    private readonly IMemoryCache _memoryCache;

    private readonly ILogger<HappyElementsBackgroundProvider> _logger;


    public HappyElementsBackgroundProvider(HttpClient httpClient, IMemoryCache memoryCache, ILogger<HappyElementsBackgroundProvider> logger)
    {
        _httpClient = httpClient;
        _memoryCache = memoryCache;
        _logger = logger;
    }


    public string ProviderId => HappyElementsGameMapping.ProviderId;


    public bool Supports(GameKey key) => key == HappyElementsGameMapping.SilverPalaceGlobal;


    public async Task<List<GameBackground>> GetBackgroundsAsync(GameKey key, CancellationToken cancellationToken = default)
    {
        if (!Supports(key))
        {
            return [];
        }
        // 与其他供应商一样留一分钟的短缓存：切换游戏会反复来问
        string cacheKey = $"{nameof(HappyElementsBackgroundProvider)}_{key}";
        if (_memoryCache.TryGetValue(cacheKey, out GameBackground? cached) && cached is not null)
        {
            return [cached];
        }

        HappyElementsLauncherTemplate? template = await HappyElementsLauncherTemplateReader.ReadAsync(cancellationToken);
        string? language = HappyElementsDiscoveryProvider.GetLauncherLanguage();
        HappyElementsTemplateAsset? asset = HappyElementsTemplateMapper.SelectBackground(template, language, DateTimeOffset.Now);
        string? name = await EnsureBackgroundAsync(asset, cancellationToken);
        if (HappyElementsTemplateMapper.ToGameBackground(name) is not GameBackground background)
        {
            return [];
        }
        _memoryCache.Set(cacheKey, background, TimeSpan.FromMinutes(1));
        return [background];
    }


    /// <summary>
    /// 把大图裁好放进缓存目录，返回缓存中的文件名；失败返回 null
    /// </summary>
    private async Task<string?> EnsureBackgroundAsync(HappyElementsTemplateAsset? asset, CancellationToken cancellationToken)
    {
        if (HappyElementsTemplateMapper.GetBackgroundCacheName(asset) is not string name)
        {
            return null;
        }
        try
        {
            string path = BackgroundService.GetBgFilePath(name);
            if (File.Exists(path))
            {
                return name;
            }
            byte[]? bytes = null;
            if (HappyElementsLauncherTemplateReader.GetLocalFile(asset!.Local) is string local)
            {
                bytes = await File.ReadAllBytesAsync(local, cancellationToken);
            }
            else if (!string.IsNullOrWhiteSpace(asset.Cdn))
            {
                bytes = await _httpClient.GetByteArrayAsync(asset.Cdn, cancellationToken);
            }
            if (bytes is null)
            {
                return null;
            }
            byte[] jpg = await CropBottomBandAsync(bytes);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // 切换游戏时会同时来问好几次，先写暂存文件再改名，免得两边同时写同一个文件
            string temp = $"{path}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllBytesAsync(temp, jpg, cancellationToken);
            try
            {
                File.Move(temp, path, true);
            }
            catch (IOException) when (File.Exists(path))
            {
                // 另一个请求已经放好了，而且正在显示
                File.Delete(temp);
            }
            return name;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache Silver Palace background image");
            return null;
        }
    }


    /// <summary>
    /// 裁掉底部的纯色带，存成 jpg。不需要裁时也重新编码，缓存文件名的扩展名才对得上。
    /// </summary>
    private static async Task<byte[]> CropBottomBandAsync(byte[] image)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(image.AsBuffer());
        input.Seek(0);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(input);
        using SoftwareBitmap bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        byte[] pixels = new byte[width * height * 4];
        bitmap.CopyToBuffer(pixels.AsBuffer());

        using var output = new InMemoryRandomAccessStream();
        var options = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(0.92, Windows.Foundation.PropertyType.Single) } };
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options);
        encoder.SetSoftwareBitmap(bitmap);
        int band = HappyElementsTemplateMapper.GetBottomBandHeight(pixels, width, height);
        if (band > 0)
        {
            encoder.BitmapTransform.Bounds = new BitmapBounds { X = 0, Y = 0, Width = (uint)width, Height = (uint)(height - band) };
        }
        await encoder.FlushAsync();

        byte[] result = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(result.AsBuffer(), (uint)result.Length, InputStreamOptions.None);
        return result;
    }

}
