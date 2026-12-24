using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI.Controls;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Core;
using Starward.Core.Games;
using Starward.Core.HoYoPlay;
using Starward.Features.GameLauncher;
using Starward.Features.HoYoPlay;
using Starward.Helpers;
using Starward.Providers.HoYo;
using Starward.RPC.GameInstall;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;


namespace Starward.Features.GameInstall;

[INotifyPropertyChanged]
public sealed partial class InstallGameDialog : ContentDialog
{

    private const double GB = 1 << 30;


    private readonly ILogger<InstallGameDialog> _logger = AppConfig.GetLogger<InstallGameDialog>();

    private readonly HoYoPlayService _hoYoPlayService = AppConfig.GetService<HoYoPlayService>();

    private readonly GameInstallService _gameInstallService = AppConfig.GetService<GameInstallService>();

    private readonly GamePackageInfoProviderRegistry _packageInfoRegistry = AppConfig.GetService<GamePackageInfoProviderRegistry>();


    public InstallGameDialog()
    {
        this.InitializeComponent();
        this.Loaded += InstallGameDialog_Loaded;
        this.Unloaded += InstallGameDialog_Unloaded;
    }



    /// <summary>
    /// 当前游戏，对话框的唯一身份来源
    /// </summary>
    public GameKey CurrentGameKey { get; set; }


    /// <summary>
    /// 兼容层：HoYoPlay 的游戏标识，由 <see cref="CurrentGameKey"/> 推导
    /// </summary>
    public GameId? CurrentGameId => HoYoGameIds.Resolve(CurrentGameKey);

    /// <summary>
    /// 已确定是米哈游游戏时使用：本对话框的在线功能都在能力判断之后才会执行。
    /// 假设不成立时立刻失败，而不是留下空引用。
    /// </summary>
    private GameId RequiredGameId => CurrentGameId
        ?? throw new GameCapabilityNotSupportedException(CurrentGameKey, GameCapability.Install,
                                                        $"Game '{CurrentGameKey}' has no HoYoPlay game id.");




    /// <summary>
    /// 非米哈游游戏由各家的 Provider 提供安装包信息
    /// </summary>
    private IGamePackageInfoProvider? _vendorProvider;


    /// <summary>
    /// 非米哈游游戏的安装包大小
    /// </summary>
    private GamePackageSize? _vendorSize;


    /// <summary>
    /// 可选的资源分级（鸣潮），没有分级的游戏为 null
    /// </summary>
    private IReadOnlyList<GameResourceTierPackage>? _vendorTiers;


    /// <summary>
    /// 选中的资源分级，没有分级可选时为 null
    /// </summary>
    private GameResourceTierPackage? SelectedResourceTier => (Segmented_SelectResourceTier.SelectedItem as SegmentedItem)?.Tag is string tier
                                                             ? _vendorTiers?.FirstOrDefault(x => x.Tier == tier)
                                                             : null;


    /// <summary>
    /// 自动创建的子目录名。米哈游游戏沿用 GameBiz（hk4e_cn 等），其他游戏用官方的默认目录名。
    /// </summary>
    private string DefaultFolderName => CurrentGameId?.GameBiz.Value
                                        ?? _vendorProvider?.GetDefaultFolderName(CurrentGameKey)
                                        ?? CurrentGameKey.GameId;



    private void InstallGameDialog_Loaded(object sender, RoutedEventArgs e)
    {
        if (CurrentGameId is not null)
        {
            SetDefaultInstallationPath();
            _ = GetGamePackageAsync();
        }
        else if (_packageInfoRegistry.GetProvider(CurrentGameKey) is IGamePackageInfoProvider provider)
        {
            _vendorProvider = provider;
            SetDefaultInstallationPath();
            _ = GetVendorPackageAsync(provider);
        }
        else
        {
            _logger.LogWarning("Installing is not supported for {key}.", CurrentGameKey);
            this.Hide();
        }
    }



    /// <summary>
    /// 非米哈游游戏没有语音包可选，也不能硬链接，只需要知道多大。
    /// 鸣潮另外可以选资源分级，和官方启动器下载前的「选择资源品质」一样。
    /// </summary>
    private async Task GetVendorPackageAsync(IGamePackageInfoProvider provider)
    {
        try
        {
            _vendorSize = await provider.GetInstallSizeAsync(CurrentGameKey);
            if (_vendorSize is null)
            {
                // 连不上网时各家也是返回 null，分不出是不是真的没有
                _logger.LogWarning("Package size of ({key}) is not available.", CurrentGameKey);
                SetResourceError(Lang.InstallGameDialog_FailedToAcquireDownloadResources);
                return;
            }
            _vendorTiers = await provider.GetResourceTiersAsync(CurrentGameKey);
            if (_vendorTiers is { Count: > 0 })
            {
                InitializeResourceTiers(_vendorTiers);
            }
            ComputePackageSize();
            CheckCanStartInstallation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Get vendor game package ({key}).", CurrentGameKey);
            SetResourceError(Lang.InstallGameDialog_FailedToAcquireDownloadResources);
        }
    }



    /// <summary>
    /// 列出各档资源与全新安装的大小，默认选官方的默认值 HD
    /// </summary>
    private void InitializeResourceTiers(IReadOnlyList<GameResourceTierPackage> tiers)
    {
        Segmented_SelectResourceTier.Items.Clear();
        SegmentedItem? selected = null;
        foreach (GameResourceTierPackage tier in tiers)
        {
            var item = new SegmentedItem
            {
                Content = $"{GameResourceTierNames.Get(tier.Tier)}  {tier.InstallBytes / GB:F2} GB",
                Tag = tier.Tier,
            };
            Segmented_SelectResourceTier.Items.Add(item);
            if (selected is null || tier.Tier is "hd")
            {
                selected = item;
            }
        }
        Segmented_SelectResourceTier.SelectedItem = selected;
        StackPanel_SelectResourceTier.Visibility = Visibility.Visible;
    }



    private void Segmented_SelectResourceTier_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ComputePackageSize();
        CheckCanStartInstallation();
    }



    private void InstallGameDialog_Unloaded(object sender, RoutedEventArgs e)
    {
        Segmented_SelectLanguage.SelectionChanged -= Segmented_SelectLanguage_SelectionChanged;
        Segmented_SelectLanguage.Items.Clear();
        Segmented_SelectResourceTier.SelectionChanged -= Segmented_SelectResourceTier_SelectionChanged;
        Segmented_SelectResourceTier.Items.Clear();
    }



    private void SetDefaultInstallationPath()
    {
        try
        {
            string? defaultFolder = AppConfig.DefaultGameInstallationPath;
            if (Directory.Exists(defaultFolder))
            {
                SetInstallationPath(Path.GetFullPath(Path.Combine(defaultFolder, DefaultFolderName)));
                return;
            }
            string baseFolder = "";
            if (AppConfig.IsAppInRemovableStorage)
            {
                if (File.Exists(AppConfig.StarwardPortableLauncherExecutePath))
                {
                    baseFolder = Path.Combine(Path.GetDirectoryName(AppConfig.StarwardPortableLauncherExecutePath)!, "Games");
                }
                else
                {
                    baseFolder = Path.Combine(Path.GetDirectoryName(AppConfig.StarwardExecutePath)!, "Games");
                }
            }
            else
            {
                string? defaultPath = AppConfig.DefaultGameInstallationPath;
                if (Directory.Exists(defaultPath))
                {
                    baseFolder = defaultPath;
                }
                else if (CurrentGameId is not null)
                {
                    baseFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "miHoYo");
                }
                else
                {
                    baseFolder = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                }
            }
            string target = Path.Combine(baseFolder, DefaultFolderName);
            if (Path.IsPathFullyQualified(target))
            {
                SetInstallationPath(Path.GetFullPath(target));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Set default install path.");
        }
    }



    private async Task GetGamePackageAsync()
    {
        try
        {
            GameConfig? config = await _hoYoPlayService.GetGameConfigAsync(RequiredGameId);
            if (config is null)
            {
                _logger.LogWarning("GameConfig of ({GameBiz}) is null.", RequiredGameId.GameBiz);
                SetResourceError(Lang.InstallGameDialog_GameResourcesDoNotExist);
                return;
            }
            if (!string.IsNullOrWhiteSpace(config.AudioPackageScanDir))
            {
                _needAudioPackage = true;
                Segmented_SelectLanguage.Visibility = Visibility.Visible;
                SetDefaultAudioPackage();
            }
            if (GameFeatureConfig.FromGameKey(CurrentGameKey).SupportHardLink)
            {
                StackPanel_HardLink.Visibility = Visibility.Visible;
            }
            if (config.DefaultDownloadMode is DownloadMode.DOWNLOAD_MODE_CHUNK or DownloadMode.DOWNLOAD_MODE_LDIFF)
            {
                var branch = await _hoYoPlayService.GetGameBranchAsync(RequiredGameId);
                if (branch is not null)
                {
                    _gameSophonChunkBuild = await _hoYoPlayService.GetGameSophonChunkBuildAsync(branch, branch.Main);
                }
            }
            if (_gameSophonChunkBuild is null)
            {
                GamePackage? package = await _hoYoPlayService.GetGamePackageAsync(RequiredGameId);
                if (package?.Main.Major is null)
                {
                    _logger.LogWarning("Install resources of ({GameBiz}) do not exist.", RequiredGameId.GameBiz);
                    SetResourceError(Lang.InstallGameDialog_GameResourcesDoNotExist);
                    return;
                }
                _gamePackage = package;
            }
            ComputePackageSize();
            CheckCanStartInstallation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Get game package.");
            SetResourceError(Lang.InstallGameDialog_FailedToAcquireDownloadResources);
        }
    }



    private void SetDefaultAudioPackage()
    {
        if (_needAudioPackage)
        {
            Segmented_SelectLanguage.SelectedIndex = CultureInfo.CurrentUICulture.Name[..2] switch
            {
                "zh" => 0,
                "en" => 1,
                "ja" => 2,
                "ko" => 3,
                _ => 2,
            };
        }
    }



    private bool _needAudioPackage;


    private AudioLanguage _audioLanguage;


    private GamePackage? _gamePackage;


    private GameSophonChunkBuild? _gameSophonChunkBuild;


    private string _selectPath;


    public string InstallationPath { get; set => SetProperty(ref field, value); }


    public string? ErrorMessage { get; set => SetProperty(ref field, value); }


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnzipSpaceText))]
    public partial long UnzipSpaceBytes { get; set; }

    public string UnzipSpaceText => UnzipSpaceBytes == 0 ? "..." : $"{UnzipSpaceBytes / GB:F2} GB";


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AvailableSpaceText))]
    public partial long AvailableSpaceBytes { get; set; }

    public string AvailableSpaceText => AvailableSpaceBytes == 0 ? "..." : $"{AvailableSpaceBytes / GB:F2} GB";


    [ObservableProperty]
    public partial bool AutomaticallyCreateSubfolderForInstall { get; set; } = AppConfig.AutomaticallyCreateSubfolderForInstall;
    partial void OnAutomaticallyCreateSubfolderForInstallChanged(bool value)
    {
        AppConfig.AutomaticallyCreateSubfolderForInstall = value;
        if (!string.IsNullOrWhiteSpace(_selectPath))
        {
            if (value)
            {
                SetInstallationPath(Path.Combine(_selectPath, DefaultFolderName));
            }
            else
            {
                SetInstallationPath(_selectPath);
            }
        }
    }



    private void ComputePackageSize()
    {
        try
        {
            long size = 0;
            List<string?> langs = Segmented_SelectLanguage.SelectedItems.Cast<SegmentedItem>().Select(x => x.Tag as string).ToList();
            if (_vendorSize is not null)
            {
                size = SelectedResourceTier?.InstallBytes ?? _vendorSize.InstallBytes;
            }
            else if (_gamePackage is not null)
            {
                size += _gamePackage.Main.Major!.GamePackages.Sum(x => x.DecompressedSize);
                foreach (string? lang in langs)
                {
                    if (_gamePackage.Main.Major.AudioPackages.FirstOrDefault(x => x.Language == lang) is GamePackageFile gamePackageFile)
                    {
                        size += gamePackageFile.DecompressedSize;
                    }
                }
            }
            else if (_gameSophonChunkBuild is not null)
            {
                foreach (GameSophonChunkManifest manifest in _gameSophonChunkBuild.Manifests)
                {
                    if (manifest.MatchingField.Length is 5 or 10 && manifest.MatchingField.Contains('-'))
                    {
                        // 跳过语音包 zh-cn or mini-zh-cn
                        continue;
                    }
                    size += manifest.Stats.UncompressedSize;
                }
                foreach (string? lang in langs)
                {
                    if (_gameSophonChunkBuild.Manifests.FirstOrDefault(x => x.MatchingField == lang) is GameSophonChunkManifest audioManifest)
                    {
                        size += audioManifest.Stats.UncompressedSize;
                    }
                }
            }
            UnzipSpaceBytes = size;
            if (AvailableSpaceBytes > 0 && UnzipSpaceBytes > AvailableSpaceBytes)
            {
                TextBlock_AvailableSpace.Foreground = App.Current.Resources["SystemFillColorCautionBrush"] as Brush;
            }
            else
            {
                TextBlock_AvailableSpace.Foreground = App.Current.Resources["TextFillColorSecondaryBrush"] as Brush;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Compute package size.");
        }
    }



    /// <summary>
    /// 拿不到安装资源的原因。<see cref="ErrorMessage"/> 每次更改路径、语音包都会重新计算，要另外记着
    /// </summary>
    private string? _resourceErrorMessage;


    private void SetResourceError(string message)
    {
        _resourceErrorMessage = message;
        CheckCanStartInstallation();
    }



    private void CheckCanStartInstallation()
    {
        try
        {
            ErrorMessage = _resourceErrorMessage;
            Button_StartInstallation.IsEnabled = false;
            if (_resourceErrorMessage is null && (_gamePackage is not null || _gameSophonChunkBuild is not null || _vendorSize is not null))
            {
                if (DriveHelper.GetDriveType(InstallationPath) is DriveType.Network && !new Uri(InstallationPath).IsUnc)
                {
                    ErrorMessage = Lang.InstallGameDialog_MappedNetworkDrivesAreNotSupportedPleaseUseANetworkSharePathStartingWithDoubleBackslashes;
                }
                else if (Path.GetPathRoot(InstallationPath) == InstallationPath)
                {
                    ErrorMessage = Lang.LauncherPage_PleaseDoNotSelectTheRootDirectoryOfADrive;
                }
                else if (Path.IsPathFullyQualified(InstallationPath))
                {
                    if (!(_needAudioPackage ^ Segmented_SelectLanguage.SelectedItems.Count > 0))
                    {
                        Button_StartInstallation.IsEnabled = true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check can start installation.");
        }
    }



    [RelayCommand]
    private async Task ChangeInstallationPathAsync()
    {
        try
        {
            string? path = await FileDialogHelper.PickFolderAsync(this.XamlRoot);
            if (Directory.Exists(path))
            {
                _selectPath = path;
                if (AutomaticallyCreateSubfolderForInstall)
                {
                    path = Path.Combine(path, DefaultFolderName);
                }
                SetInstallationPath(path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Change installation path.");
        }
    }



    private void SetInstallationPath(string path)
    {
        try
        {
            TextBlock_InstallationPath.FontSize = 14;
            InstallationPath = path;
            AvailableSpaceBytes = DriveHelper.GetDriveAvailableSpace(path);
            CheckCanStartInstallation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Set installation path.");
        }
    }



    private void Segmented_SelectLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _audioLanguage = AudioLanguage.None;
        foreach (SegmentedItem item in Segmented_SelectLanguage.SelectedItems.Cast<SegmentedItem>())
        {
            if (item.Tag is string lang)
            {
                _audioLanguage |= lang switch
                {
                    "zh-cn" => AudioLanguage.Chinese,
                    "en-us" => AudioLanguage.English,
                    "ja-jp" => AudioLanguage.Japanese,
                    "ko-kr" => AudioLanguage.Korean,
                    _ => AudioLanguage.None,
                };
            }
        }

        ComputePackageSize();
        CheckCanStartInstallation();
    }



    [RelayCommand]
    private async Task StartInstallationAsync()
    {
        try
        {
            ErrorMessage = null;
            if (InstallGameIds.Resolve(CurrentGameKey) is not GameId installGameId)
            {
                return;
            }
            GameInstallContext? task = await _gameInstallService.StartInstallAsync(installGameId, InstallationPath, _audioLanguage, SelectedResourceTier?.Tier);
            if (task is not null && task.State is not GameInstallState.Stop and not GameInstallState.Error)
            {
                GameLauncherService.ChangeGameInstallPath(CurrentGameKey, InstallationPath);
                WeakReferenceMessenger.Default.Send(new GameInstallTaskStartedMessage(task));
                if (_selectPath is not null && InstallationPath.EndsWith(DefaultFolderName))
                {
                    AppConfig.DefaultGameInstallationPath = _selectPath;
                }
                Close();
            }
            else if (task?.State is GameInstallState.Error)
            {
                ErrorMessage = string.IsNullOrWhiteSpace(task.ErrorMessage) ? Lang.DownloadGamePage_UnknownError : task.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start installation.");
            ErrorMessage = ex.Message;
        }
    }




    [RelayCommand]
    private void Close()
    {
        this.Hide();
    }



    private void TextBlock_IsTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args)
    {
        if (sender.FontSize > 12)
        {
            sender.FontSize--;
        }
    }



}
