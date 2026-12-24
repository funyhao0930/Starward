using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Starward.Core;
using Starward.Core.Games;
using Starward.Core.HoYoPlay;
using Starward.Features.Background;
using Starward.Features.CloudGame;
using Starward.Features.GameInstall;
using Starward.Features.HoYoPlay;
using Starward.Features.Overlay;
using Starward.Features.ViewHost;
using Starward.Frameworks;
using Starward.Helpers;
using Starward.RPC.GameInstall;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Timers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;


namespace Starward.Features.GameLauncher;

public sealed partial class GameLauncherPage : PageBase
{


    private readonly ILogger<GameLauncherPage> _logger = AppConfig.GetLogger<GameLauncherPage>();

    private readonly GameLauncherService _gameLauncherService = AppConfig.GetService<GameLauncherService>();

    private readonly GamePackageService _gamePackageService = AppConfig.GetService<GamePackageService>();

    private readonly BackgroundService _backgroundService = AppConfig.GetService<BackgroundService>();

    private readonly GameInstallService _gameInstallService = AppConfig.GetService<GameInstallService>();

    private readonly HoYoPlayService _hoYoPlayService = AppConfig.GetService<HoYoPlayService>();


    private readonly IGameProviderRegistry _providerRegistry = AppConfig.GetService<IGameProviderRegistry>();

    private readonly GamePackageInfoProviderRegistry _packageInfoRegistry = AppConfig.GetService<GamePackageInfoProviderRegistry>();


    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _dispatchTimer;


    public GameLauncherPage()
    {
        this.InitializeComponent();
        _dispatchTimer = DispatcherQueue.CreateTimer();
        _dispatchTimer.Interval = TimeSpan.FromMilliseconds(100);
        _dispatchTimer.Tick += UpdateGameInstallTaskProgress;
        // 右下角的预下载、游戏时间、开始游戏：指针移上去时单独轻微放大
        Button_Predownload.AttachHoverScale();
        Button_PlayTime.AttachHoverScale();
        Button_StartGame.AttachHoverScale();
        InitializeMotionPreview();
    }


    /// <summary>
    /// Debug 版的动画预览快捷键，见 GameLauncherPage.MotionPreview.cs
    /// </summary>
    partial void InitializeMotionPreview();



    protected override void OnLoaded()
    {
        InitializeGameFeature();
        CheckLaunchOptions();
        CheckGameVersion();
        UpdateGameInstallTask();
        CheckCloudGame();
        _ = InitializeGameServerAsync();
        _ = InitializeBackgameImageSwitcherAsync();
        WeakReferenceMessenger.Default.Register<GameInstallPathChangedMessage>(this, OnGameInstallPathChanged);
        WeakReferenceMessenger.Default.Register<MainWindowStateChangedMessage>(this, OnMainWindowStateChanged);
        WeakReferenceMessenger.Default.Register<RemovableStorageDeviceChangedMessage>(this, OnRemovableStorageDeviceChanged);
        WeakReferenceMessenger.Default.Register<GameInstallTaskStartedMessage>(this, OnGameInstallTaskStarted);
        WeakReferenceMessenger.Default.Register<BackgroundChangedMessage>(this, OnBackgroundChanged);
    }



    protected override void OnUnloaded()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        _dispatchTimer.Tick -= UpdateGameInstallTaskProgress;
        _dispatchTimer.Stop();
        BackgroundImages = null!;
    }




    private void InitializeGameFeature()
    {
        GameFeatureConfig feature = GameFeatureConfig.FromGameKey(CurrentGameKey);
        if (feature.SupportCloudGame)
        {
            Button_CloudGame.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
        }
        if (feature.SupportGameAccountSwitcher && AppConfig.EnableGameAccountSwitcher)
        {
            EnableGameAccountSwitcher = true;
        }
    }


    public bool EnableGameAccountSwitcher { get; set => SetProperty(ref field, value); }



    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstalledLocateGameEnabled))]
    public partial GameState GameState { get; set; }




    [RelayCommand]
    private async Task ClickStartGameButtonAsync()
    {
        await Task.Delay(1);
        switch (GameState)
        {
            case GameState.None:
                break;
            case GameState.StartGame:
                await StartGameAsync();
                break;
            case GameState.GameIsRunning:
            case GameState.InstallGame:
                await InstallGameAsync();
                break;
            case GameState.Installing:
                await ChangeGameInstallTaskStateAsync();
                break;
            case GameState.UpdateGame:
                await UpdateGameAsync();
                break;
            case GameState.UpdatePlugin:
            case GameState.ResumeDownload:
                await ResumeDownloadAsync();
                break;
            case GameState.ComingSoon:
                break;
            default:
                break;
        }
    }




    #region Game Server


    public List<GameServerConfig>? GameServers { get; set => SetProperty(ref field, value); }

    [ObservableProperty]
    public partial GameServerConfig? SelectedGameServer { get; set; }
    partial void OnSelectedGameServerChanged(GameServerConfig? oldValue, GameServerConfig? newValue)
    {
        if (oldValue is not null && newValue is not null)
        {
            AppConfig.LastGameIdOfBH3Global = newValue.GameId;
            WeakReferenceMessenger.Default.Send(new BH3GlobalGameServerChangedMessage(newValue.GameId));
        }
    }


    /// <summary>
    /// 该游戏是否走 HoYoPlay 的接口（版本、区服、DX12 开关都从那里来）。
    /// <para/>
    /// 以前用「能不能安装」判断，那时只有米哈游游戏能安装；现在鸣潮等游戏也由 Starward 安装，
    /// 但它们的安装包信息来自各家自己的接口，见 <see cref="VendorPackageInfoProvider"/>。
    /// </summary>
    private bool IsHoYoPlayGame => CurrentGameId is not null && _providerRegistry.SupportsCapability(CurrentGameKey, GameCapability.Install);


    /// <summary>
    /// 由 Starward 自己的下载器安装的非米哈游游戏，提供版本、预下载等信息；其他游戏为 null
    /// </summary>
    private IGamePackageInfoProvider? VendorPackageInfoProvider => !IsHoYoPlayGame && _providerRegistry.SupportsCapability(CurrentGameKey, GameCapability.Install)
                                                                  ? _packageInfoRegistry.GetProvider(CurrentGameKey)
                                                                  : null;


    /// <summary>
    /// 初始化区服选项，仅崩坏三国际服使用
    /// </summary>
    /// <returns></returns>
    private async Task InitializeGameServerAsync()
    {
        try
        {
            if (!IsHoYoPlayGame)
            {
                return;
            }
            GameInfo? gameInfo;
            if (CurrentGameBiz == GameBiz.bh3_global)
            {
                gameInfo = await _hoYoPlayService.GetGameInfoAsync(GameId.FromGameBiz(GameBiz.bh3_global)!);
            }
            else
            {
                gameInfo = await _hoYoPlayService.GetGameInfoAsync(RequiredGameId);
            }
            if (gameInfo?.GameServerConfigs?.Count > 0)
            {
                GameServers = gameInfo.GameServerConfigs;
                if (GameServers.FirstOrDefault(x => x.GameId == RequiredGameId.Id) is GameServerConfig config)
                {
                    SelectedGameServer = config;
                }
                else
                {
                    SelectedGameServer = GameServers.FirstOrDefault();
                    if (SelectedGameServer is not null)
                    {
                        // 记录选择而不是就地改写身份对象，HoYoGameIds 解析时会读取它
                        AppConfig.LastGameIdOfBH3Global = SelectedGameServer.GameId;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize game server");
        }
    }



    #endregion




    #region Game Version


    public string? GameInstallPath { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// 可移动存储设备提示
    /// </summary>
    public bool IsInstallPathRemovableTipEnabled { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// 已安装？定位游戏
    /// </summary>
    public bool InstalledLocateGameEnabled => GameState is GameState.InstallGame && !IsInstallPathRemovableTipEnabled;

    /// <summary>
    /// 预下载按钮是否可用
    /// </summary>
    /// <summary>
    /// 预下载按钮的显示由这里控制，不用绑定：消失时要先播完退场再折叠。
    /// 这一排靠右对齐、预下载在最左边，出现或消失时旁边的按钮本来就不会移动
    /// </summary>
    private async Task UpdatePredownloadButtonAsync(bool visible)
    {
        if (visible)
        {
            Button_Predownload.Visibility = Visibility.Visible;
            await Button_Predownload.EnterAsync(offsetY: 8, fromScale: 0.9f, blur: MotionTokens.BlurSubtle);
        }
        else if (Button_Predownload.Visibility is Visibility.Visible)
        {
            await Button_Predownload.ExitAsync(toScale: 0.9f);
            if (!IsPredownloadButtonEnabled)
            {
                Button_Predownload.Visibility = Visibility.Collapsed;
            }
        }
    }


    public bool IsPredownloadButtonEnabled
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                _ = UpdatePredownloadButtonAsync(value);
            }
        }
    }

    /// <summary>
    /// 预下载是否完成
    /// </summary>
    public bool IsPredownloadFinished { get; set => SetProperty(ref field, value); }


    private Version? localGameVersion;


    private Version? latestGameVersion;


    private Version? predownloadGameVersion;


    private bool isGameExeExists;


    /// <summary>
    /// 是否显示 DX12 选项
    /// </summary>
    public bool IsDX12OptionVisible { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// DX12 配置
    /// </summary>
    private GameDXConfig? _dxConfig;


    /// <summary>
    /// 启用 DX12
    /// </summary>
    public bool EnableDX12
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.SetEnableDX12(CurrentGameBiz, value);
            }
        }
    }


    /// <summary>
    /// 是否显示 DX11 选项
    /// </summary>
    public bool IsDX11OptionVisible { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 是否显示停用 DLSS 选项
    /// </summary>
    public bool IsDisableDlssOptionVisible { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 是否显示资源分级选单：装了不止一档才有得选
    /// </summary>
    public bool IsResourceTierOptionVisible { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 启动时会用的资源分级
    /// </summary>
    public string? ResourceTierText { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 开关与分级选单都没有时整块都不显示
    /// </summary>
    public bool IsLaunchOptionsVisible { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 启用 DX11
    /// </summary>
    public bool EnableDX11
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.SetEnableDX11(CurrentGameBiz, value);
            }
        }
    }


    /// <summary>
    /// 停用 DLSS
    /// </summary>
    public bool DisableDlss
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.SetDisableDlss(CurrentGameBiz, value);
            }
        }
    }


    /// <summary>
    /// 检查启动页上要显示哪些额外的启动开关。
    /// <para/>
    /// 哪款游戏有哪个开关不写在这里：参数由 <see cref="GameDescriptor"/> 给出，
    /// 给了就显示。目前终末地默认用 DX12 需要能退回 DX11，
    /// 鸣潮的官方启动器则同时提供 DX11 与停用 DLSS 两个「游戏异常时选择」的开关。
    /// </summary>
    private void CheckLaunchOptions()
    {
        GameDescriptor? descriptor = CurrentGameKey.IsValid ? _providerRegistry.GetGame(CurrentGameKey) : null;
        IsDX11OptionVisible = !string.IsNullOrWhiteSpace(descriptor?.DX11LaunchArgument);
        IsDisableDlssOptionVisible = !string.IsNullOrWhiteSpace(descriptor?.DisableDlssLaunchArgument);
        IsLaunchOptionsVisible = IsDX11OptionVisible || IsDisableDlssOptionVisible || IsResourceTierOptionVisible;
        if (IsDX11OptionVisible)
        {
            EnableDX11 = AppConfig.GetEnableDX11(CurrentGameBiz);
        }
        if (IsDisableDlssOptionVisible)
        {
            DisableDlss = AppConfig.GetDisableDlss(CurrentGameBiz);
        }
    }


    /// <summary>
    /// 检查装了哪几档资源（鸣潮 3.7.0 起的「用户端资源分级」）。
    /// <para/>
    /// 同样不按游戏判断：启动 Provider 实现了 <see cref="IGameResourceTierProvider"/> 才有这回事。
    /// 只装了一档时没得选，启动时自动带那一档，选单也就不显示。
    /// 安装目录与装了哪几档都会变（换目录、安装或修复完成），所以跟着 <see cref="CheckGameVersion"/> 一起重查。
    /// </summary>
    private void CheckResourceTiers()
    {
        GameResourceTierState? state = null;
        try
        {
            if (GameInstallPath is not null
                && !IsInstallPathRemovableTipEnabled
                && CurrentGameKey.IsValid
                && _providerRegistry.GetLaunchProvider(CurrentGameKey.ProviderId) is IGameResourceTierProvider provider)
            {
                state = provider.GetResourceTierState(CurrentGameKey, GameInstallPath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Check resource tiers");
        }

        MenuFlyout_ResourceTier.Items.Clear();
        if (state is { InstalledTiers.Count: > 1 })
        {
            foreach (string tier in state.InstalledTiers)
            {
                var item = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem
                {
                    Text = GameResourceTierNames.Get(tier),
                    Tag = tier,
                    GroupName = "ResourceTier",
                    IsChecked = tier == state.LaunchTier,
                };
                item.Click += RadioMenuFlyoutItem_ResourceTier_Click;
                MenuFlyout_ResourceTier.Items.Add(item);
            }
            ResourceTierText = GameResourceTierNames.Get(state.LaunchTier);
            IsResourceTierOptionVisible = true;
        }
        else
        {
            IsResourceTierOptionVisible = false;
        }
        IsLaunchOptionsVisible = IsDX11OptionVisible || IsDisableDlssOptionVisible || IsResourceTierOptionVisible;
    }


    private void RadioMenuFlyoutItem_ResourceTier_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem { Tag: string tier })
        {
            AppConfig.SetResourceTier(CurrentGameBiz, tier);
            ResourceTierText = GameResourceTierNames.Get(tier);
        }
    }


    private async void CheckGameVersion()
    {
        try
        {
            GameInstallPath = GameLauncherService.GetGameInstallPath(CurrentGameKey, out bool storageRemoved);
            IsInstallPathRemovableTipEnabled = storageRemoved;
            CheckResourceTiers();
            if (GameInstallPath is null || storageRemoved)
            {
                GameState = GameState.InstallGame;
                return;
            }
            // 只支持启动的游戏没有版本接口，本地版本号读不到也不影响启动
            GameDescriptor? descriptor = GameKeyResolver.Resolve(CurrentGameBiz.Value) is GameKey gameKey
                                       ? _providerRegistry.GetGame(gameKey)
                                       : null;
            bool supportsVersionCheck = descriptor?.HasCapability(GameCapability.VersionCheck) ?? true;

            isGameExeExists = await _gameLauncherService.IsGameExeExistsAsync(CurrentGameKey);
            localGameVersion = await _gameLauncherService.GetLocalGameVersionAsync(CurrentGameKey);
            if (isGameExeExists && (localGameVersion != null || !supportsVersionCheck))
            {
                GameState = GameState.StartGame;
            }
            else
            {
                GameState = GameState.ResumeDownload;
                return;
            }
            await CheckGameRunningAsync();
            if (VendorPackageInfoProvider is IGamePackageInfoProvider vendor)
            {
                // Starward 自己能更新的游戏，按钮直接接到下载器上
                await CheckVendorPackageStateAsync(vendor);
                return;
            }
            if (!IsHoYoPlayGame)
            {
                // VersionCheck 说的是「读得到本地版本号」，上面已经用过了；
                // 下面要问的是官方的最新版本，那是下载接口的一部分，没有下载器就到此为止。
                // 但有些游戏自己公布了版本号，能提醒一句「该去官方启动器更新了」
                await CheckOfficialLauncherUpdateAsync();
                return;
            }
            (latestGameVersion, predownloadGameVersion) = await _gameLauncherService.GetLatestGameVersionAsync(RequiredGameId);
            if (latestGameVersion > localGameVersion)
            {
                GameState = GameState.UpdateGame;
                return;
            }
            if (predownloadGameVersion > localGameVersion)
            {
                IsPredownloadButtonEnabled = true;
                IsPredownloadFinished = await _gamePackageService.CheckPreDownloadFinishedAsync(RequiredGameId);
            }
            _ = CheckDX12ConfigAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check game version");
        }
    }



    /// <summary>
    /// 官方启动器有没有新版本。
    /// <para/>
    /// 只是提醒，不改 <see cref="GameState"/>：更新状态会把按钮接到下载器上，
    /// 而这些游戏没有下载器，更新要回官方启动器做。
    /// </summary>
    private async Task CheckOfficialLauncherUpdateAsync()
    {
        try
        {
            OfficialLauncherUpdateText = null;
            // 本机版本号读不到时不能就此放弃：终末地的版本文件是加密的，
            // 它改比安装清单的校验值，要不要更新由供应商自己判断
            if (string.IsNullOrWhiteSpace(GameInstallPath))
            {
                return;
            }
            IGameDiscoveryProvider? discovery = _providerRegistry.GetDiscoveryProvider(CurrentGameKey.ProviderId);
            if (discovery is null)
            {
                return;
            }
            GameUpdateInfo? update = await discovery.GetUpdateInfoAsync(CurrentGameKey, GameInstallPath, localGameVersion);
            if (update is null)
            {
                return;
            }
            Version latest = update.LatestVersion;
            _logger.LogInformation("Published version of ({key}): local {local}, latest {latest}, update {update}, source {source}.", CurrentGameKey, localGameVersion, latest, update.UpdateAvailable, discovery.LatestVersionSource);
            if (update.UpdateAvailable)
            {
                // 各家公布的版本号说的不是同一个东西，措辞跟着供应商走，
                // 见 IGameDiscoveryProvider.LatestVersionSource
                OfficialLauncherUpdateText = string.Format(discovery.LatestVersionSource switch
                {
                    GameVersionSource.Game => Lang.GameLauncherPage_GameUpdateAvailable,
                    _ => Lang.GameLauncherPage_OfficialLauncherUpdateAvailable,
                }, latest);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Check official launcher update ({key})", CurrentGameKey);
        }
    }


    /// <summary>
    /// 官方启动器有新版本时的提示文字，没有时为 null
    /// </summary>
    public string? OfficialLauncherUpdateText { get; set => SetProperty(ref field, value); }



    /// <summary>
    /// 非米哈游游戏最近一次查到的安装包状态
    /// </summary>
    private GamePackageState? _vendorPackageState;


    /// <summary>
    /// 非米哈游游戏的更新与预下载，信息来自各家的 <see cref="IGamePackageInfoProvider"/>
    /// </summary>
    private async Task CheckVendorPackageStateAsync(IGamePackageInfoProvider provider)
    {
        try
        {
            OfficialLauncherUpdateText = null;
            if (string.IsNullOrWhiteSpace(GameInstallPath))
            {
                return;
            }
            _vendorPackageState = await provider.GetStateAsync(CurrentGameKey, GameInstallPath);
            if (_vendorPackageState is null)
            {
                return;
            }
            _logger.LogInformation("Package state of ({key}): local {local}, latest {latest}, update {update}, predownload {predownload} (finished {finished}).",
                                   CurrentGameKey, _vendorPackageState.LocalVersion, _vendorPackageState.LatestVersion, _vendorPackageState.UpdateAvailable,
                                   _vendorPackageState.PredownloadVersion, _vendorPackageState.PredownloadFinished);
            if (_vendorPackageState.UpdateAvailable)
            {
                GameState = GameState.UpdateGame;
                return;
            }
            if (_vendorPackageState.PredownloadVersion is not null)
            {
                IsPredownloadButtonEnabled = true;
                IsPredownloadFinished = _vendorPackageState.PredownloadFinished;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Check package state ({key})", CurrentGameKey);
        }
    }



    /// <summary>
    /// 检查 DX12 配置
    /// </summary>
    /// <returns></returns>
    private async Task CheckDX12ConfigAsync()
    {
        try
        {
            if (!IsHoYoPlayGame)
            {
                return;
            }
            EnableDX12 = AppConfig.GetEnableDX12(CurrentGameBiz);
            if (EnableDX12)
            {
                IsDX12OptionVisible = true;
            }

            List<GameDXConfig> dxConfigs = await _hoYoPlayService.GetGameDXConfigsAsync([RequiredGameId]);
            _dxConfig = dxConfigs.FirstOrDefault(x => x.GameId == RequiredGameId);

            if (_dxConfig?.EnableDXSwitch is true)
            {
                IsDX12OptionVisible = true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check DX12 config");
        }
    }


    /// <summary>
    /// 获取 DX12 启动参数
    /// </summary>
    /// <returns></returns>
    public string? GetDX12LaunchArgument()
    {
        if (EnableDX12 && _dxConfig is not null)
        {
            return _dxConfig.CmdArgs;
        }
        return null;
    }


    /// <summary>
    /// 显示 DX12 说明对话框
    /// </summary>
    private async void Hyperlink_DX12Intro_Click(Microsoft.UI.Xaml.Documents.Hyperlink sender, Microsoft.UI.Xaml.Documents.HyperlinkClickEventArgs args)
    {
        if (_dxConfig is not null)
        {
            await new DX12IntroDialog { GameDXConfig = _dxConfig, XamlRoot = this.XamlRoot }.ShowAsync();
        }
    }



    /// <summary>
    /// 定位游戏路径
    /// </summary>
    /// <returns></returns>
    private async Task LocateGameAsync()
    {
        try
        {
            string? folder = await FileDialogHelper.PickFolderAsync(this.XamlRoot);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                if (DriveHelper.GetDriveType(folder) is DriveType.Network && !new Uri(folder).IsUnc)
                {
                    InAppToast.MainWindow?.Warning(null, Lang.InstallGameDialog_MappedNetworkDrivesAreNotSupportedPleaseUseANetworkSharePathStartingWithDoubleBackslashes, 0);
                }
                else
                {
                    GameLauncherService.ChangeGameInstallPath(CurrentGameKey, folder);
                    CheckGameVersion();
                    WeakReferenceMessenger.Default.Send(new GameInstallPathChangedMessage());
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Locate game");
        }
    }



    /// <summary>
    /// 定位游戏路径
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="args"></param>
    private async void Hyperlink_LocateGame_Click(Microsoft.UI.Xaml.Documents.Hyperlink sender, Microsoft.UI.Xaml.Documents.HyperlinkClickEventArgs args)
    {
        await LocateGameAsync();
    }




    private void OnGameInstallPathChanged(object _, GameInstallPathChangedMessage message)
    {
        CheckGameVersion();
    }




    private void OnMainWindowStateChanged(object _, MainWindowStateChangedMessage message)
    {
        try
        {
            if (message.Activate && (message.ElapsedOver(TimeSpan.FromMinutes(10)) || message.IsCrossingHour))
            {
                CheckGameVersion();
            }
        }
        catch { }
    }




    private void OnRemovableStorageDeviceChanged(object _, RemovableStorageDeviceChangedMessage message)
    {
        try
        {
            CheckGameVersion();
        }
        catch { }
    }




    #endregion




    #region Start Game




    private Timer processTimer;


    [ObservableProperty]
    private partial Process? GameProcess { get; set; }
    partial void OnGameProcessChanged(Process? oldValue, Process? newValue)
    {
        processTimer?.Stop();
        if (processTimer is null)
        {
            processTimer = new(1000);
            processTimer.Elapsed += (_, _) => CheckGameExited();
        }
        if (newValue != null)
        {
            processTimer?.Start();
            RunningGameInfo = $"{newValue.ProcessName}.exe ({newValue.Id})";
            RunningGameService.AddRuninngGame(CurrentGameBiz, newValue);
        }
        else
        {
            RunningGameInfo = null;
            _logger.LogInformation("Game process exited");
        }
    }



    public string? RunningGameInfo { get; set => SetProperty(ref field, value); }


    public string? RunningGameTime { get; set => SetProperty(ref field, value); }


    private async Task<bool> CheckGameRunningAsync()
    {
        try
        {
            GameProcess = await _gameLauncherService.GetGameProcessAsync(CurrentGameKey);
            if (GameProcess != null)
            {
                GameState = GameState.GameIsRunning;
                RunningGameTime = TimeSpanToString(DateTime.Now - GameProcess.StartTime);
                _logger.LogInformation("Game is running ({name}, {pid})", GameProcess.ProcessName, GameProcess.Id);
                return true;
            }
        }
        catch { }
        return false;
    }




    private void CheckGameExited()
    {
        try
        {
            if (GameProcess != null)
            {
                if (GameProcess.HasExited)
                {
                    DispatcherQueue.TryEnqueue(() => RunningGameTime = null);
                    DispatcherQueue.TryEnqueue(CheckGameVersion);
                    GameProcess = null;
                }
                else
                {
                    DispatcherQueue?.TryEnqueue(() => RunningGameTime = TimeSpanToString(DateTime.Now - GameProcess.StartTime));
                }
            }
        }
        catch { }
    }



    private static string TimeSpanToString(TimeSpan value)
    {
        return $"{value.Days * 24 + value.Hours:D2}:{value.Minutes:D2}:{value.Seconds:D2}";
    }



    /// <summary>
    /// 启动命令没结束时开始按钮是停用的。经过官方启动器的游戏，为了记录游玩时间会一直等到玩家按开始，
    /// 启动器留在后台就可能等上几小时，按钮不能跟着停用那么久。
    /// </summary>
    private static readonly TimeSpan StartButtonWaitLimit = TimeSpan.FromMinutes(10);


    [RelayCommand]
    private async Task StartGameAsync()
    {
        try
        {
            Task<Process?> start = _gameLauncherService.StartGameAsync(CurrentGameKey);
            if (await Task.WhenAny(start, Task.Delay(StartButtonWaitLimit)) != start)
            {
                // 按钮先恢复，等待留在后台
                _ = WaitForGameStartedAsync(start);
                return;
            }
            OnGameStarted(await start);
        }
        catch (FileNotFoundException ex)
        {
            // 游戏本体在、官方启动器却不见了的时候，重新检查版本看不出任何变化，要说清楚缺了什么
            InAppToast.MainWindow?.Error(ex.Message, ex.FileName);
            CheckGameVersion();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start game");
            InAppToast.MainWindow?.Error(ex);
        }
    }


    private async Task WaitForGameStartedAsync(Task<Process?> start)
    {
        try
        {
            OnGameStarted(await start);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Wait for game started");
        }
    }


    private void OnGameStarted(Process? process)
    {
        if (process is not null)
        {
            GameState = GameState.GameIsRunning;
            GameProcess = process;
            WeakReferenceMessenger.Default.Send(new GameStartedMessage());
        }
    }




    #endregion




    #region Install Game




    private async Task InstallGameAsync()
    {
        try
        {
            if (_gameInstallTask is null)
            {
                await new InstallGameDialog { CurrentGameKey = CurrentGameKey, XamlRoot = this.XamlRoot, }.ShowAsync();
            }
            else
            {
                await ChangeGameInstallTaskStateAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Install game {GameBiz}", CurrentGameBiz);
            InAppToast.MainWindow?.Error(ex);
        }
    }



    private async Task ResumeDownloadAsync()
    {
        try
        {
            if (!Directory.Exists(GameInstallPath) || InstallGameId is not GameId installGameId)
            {
                CheckGameVersion();
                return;
            }
            AudioLanguage audio = await _gamePackageService.GetAudioLanguageAsync(installGameId, GameInstallPath);
            var task = await _gameInstallService.StartInstallAsync(installGameId, GameInstallPath, audio);
            if (task is not null)
            {
                _gameInstallTask = task;
                _dispatchTimer.Start();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resume download {GameBiz}", CurrentGameBiz);
            InAppToast.MainWindow?.Error(ex);
        }
    }






    #endregion




    #region Predownload




    [RelayCommand]
    private async Task PredownloadAsync()
    {
        try
        {
            if (_gameInstallTask is null)
            {
                await new PreDownloadDialog { CurrentGameKey = this.CurrentGameKey, XamlRoot = this.XamlRoot }.ShowAsync();
            }
            else if (_gameInstallTask.Operation is GameInstallOperation.Predownload)
            {
                if (_gameInstallTask.State is GameInstallState.Stop or GameInstallState.Paused or GameInstallState.Error or GameInstallState.Queueing)
                {
                    await _gameInstallService.ContinueTaskAsync(_gameInstallTask);
                    _dispatchTimer.Start();
                }
                else if (_gameInstallTask.State is GameInstallState.Waiting or GameInstallState.Downloading or GameInstallState.Decompressing or GameInstallState.Merging or GameInstallState.Verifying)
                {
                    await _gameInstallService.PauseTaskAsync(_gameInstallTask);
                    _dispatchTimer.Start();
                }
                else
                {
                    // GameInstallState.Stop
                    CheckGameVersion();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, nameof(PredownloadAsync));
            if (_gameInstallTask?.Operation is GameInstallOperation.Predownload)
            {
                _gameInstallTask.State = GameInstallState.Error;
                _gameInstallTask.ErrorMessage = ex.Message;
                // 出错后计时器已经停了，再启动一次才会显示新的错误
                _dispatchTimer.Start();
            }
            else
            {
                InAppToast.MainWindow?.Error(ex);
            }
        }
    }





    #endregion



    #region Update



    private async Task UpdateGameAsync()
    {
        try
        {
            bool updateAvailable = IsHoYoPlayGame
                                 ? localGameVersion is not null && latestGameVersion > localGameVersion
                                 : _vendorPackageState?.UpdateAvailable is true;
            if (updateAvailable && InstallGameId is GameId installGameId)
            {
                AudioLanguage audio = await _gamePackageService.GetAudioLanguageAsync(installGameId, GameInstallPath);
                GameInstallContext? task = await _gameInstallService.StartUpdateAsync(installGameId, GameInstallPath!, audio);
                if (task is not null)
                {
                    _gameInstallTask = task;
                    _dispatchTimer.Start();
                }
            }
            else
            {
                CheckGameVersion();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Update game {GameBiz}", CurrentGameBiz);
            InAppToast.MainWindow?.Error(ex);
        }
    }



    #endregion



    #region Game Install Task




    private GameInstallContext? _gameInstallTask;



    private async Task ChangeGameInstallTaskStateAsync()
    {
        try
        {
            if (_gameInstallTask is null)
            {
                CheckGameVersion();
            }
            else if (_gameInstallTask.Operation is not GameInstallOperation.Predownload)
            {
                if (_gameInstallTask.State is GameInstallState.Stop or GameInstallState.Paused or GameInstallState.Error or GameInstallState.Queueing)
                {
                    await _gameInstallService.ContinueTaskAsync(_gameInstallTask);
                    _dispatchTimer.Start();
                }
                else if (_gameInstallTask.State is GameInstallState.Waiting or GameInstallState.Downloading or GameInstallState.Decompressing or GameInstallState.Merging or GameInstallState.Verifying)
                {
                    await _gameInstallService.PauseTaskAsync(_gameInstallTask);
                    _dispatchTimer.Start();
                }
                else
                {
                    // GameInstallState.Stop
                    CheckGameVersion();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Change game install task state {GameBiz}", CurrentGameBiz);
            InAppToast.MainWindow?.Error(ex);
        }
    }



    private void UpdateGameInstallTask()
    {
        try
        {
            if (InstallGameId is GameId installGameId)
            {
                _gameInstallTask ??= _gameInstallService.GetGameInstallTask(installGameId);
            }
            if (_gameInstallTask is not null)
            {
                if (_gameInstallTask.Operation is GameInstallOperation.Predownload)
                {
                    IsPredownloadButtonEnabled = true;
                }
                _dispatchTimer.Start();
            }
        }
        catch { }
    }



    private void OnGameInstallTaskStarted(object _, GameInstallTaskStartedMessage message)
    {
        if (InstallGameId is GameId installGameId && message.InstallTask.GameId == installGameId)
        {
            _gameInstallTask = message.InstallTask;
            _dispatchTimer.Start();
        }
    }



    private void UpdateGameInstallTaskProgress(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (_gameInstallTask is null)
        {
            _dispatchTimer.Stop();
            return;
        }
        try
        {
            if (_gameInstallTask.Operation is GameInstallOperation.Predownload)
            {
                Button_Predownload.UpdateGameInstallTaskState(_gameInstallTask);
            }
            else
            {
                GameState = GameState.Installing;
                Button_StartGame.UpdateGameInstallTaskState(_gameInstallTask);
            }
            if (_gameInstallTask.State is GameInstallState.Error)
            {
                _dispatchTimer.Stop();
            }
            else if (_gameInstallTask.State is GameInstallState.Stop or GameInstallState.Finish)
            {
                _dispatchTimer.Stop();
                _gameInstallTask = null;
                CheckGameVersion();
            }
        }
        catch { }
    }




    #endregion




    #region Drop Background File




    private void RootGrid_DragOver(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            Border_BackgroundDragIn.Opacity = 1;
        }
    }




    private async void RootGrid_Drop(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        Border_BackgroundDragIn.Opacity = 0;
        var defer = e.GetDeferral();
        try
        {
            if ((await e.DataView.GetStorageItemsAsync()).FirstOrDefault() is StorageFile file)
            {
                string? name = await BackgroundService.ChangeCustomBackgroundFileAsync(file);
                if (string.IsNullOrWhiteSpace(name))
                {
                    return;
                }
                AppConfig.SetCustomBg(CurrentGameBiz, name);
                AppConfig.SetEnableCustomBg(CurrentGameBiz, true);
                WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage());
            }
        }
        catch (COMException ex)
        {
            InAppToast.MainWindow?.Error(Lang.GameLauncherSettingDialog_CannotDecodeFile);
            _logger.LogError(ex, "Change custom background failed");
        }
        catch (Exception ex)
        {
            InAppToast.MainWindow?.Error(Lang.GameLauncherSettingDialog_AnUnknownErrorOccurredPleaseCheckTheLogs);
            _logger.LogError(ex, "Change custom background failed");
        }
        defer.Complete();
    }



    private void RootGrid_DragLeave(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        Border_BackgroundDragIn.Opacity = 0;
    }



    #endregion




    #region Game Setting



    [RelayCommand]
    private async Task OpenGameLauncherSettingDialogAsync()
    {
        await new GameLauncherSettingDialog { CurrentGameKey = this.CurrentGameKey, XamlRoot = this.XamlRoot }.ShowAsync();
    }




    #endregion



    #region Switch Background Image


    private const string PlayIcon = "\uF5B0";

    private const string PauseIcon = "\uE62E";


    public List<GameBackground> BackgroundImages { get; set => SetProperty(ref field, value); }

    public bool CanStopVideo { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// 不止一张背景才有得切换，只有一张时不显示页码指示器
    /// </summary>
    public bool CanSwitchBackground { get; set => SetProperty(ref field, value); }

    public string StartStopButtonIcon { get; set => SetProperty(ref field, value); }


    private int currentBackgroundImageIndex;
    public int CurrentBackgroundImageIndex
    {
        get => currentBackgroundImageIndex;
        set
        {
            if (SetProperty(ref currentBackgroundImageIndex, value))
            {
                ChangeBackgroundImageIndex(value);
            }
        }
    }


    private void OnBackgroundChanged(object _, BackgroundChangedMessage message)
    {
        if (message.GameBackground is null)
        {
            _ = InitializeBackgameImageSwitcherAsync();
        }
    }


    private async Task InitializeBackgameImageSwitcherAsync()
    {
        try
        {
            CanStopVideo = false;
            BackgroundImages = await _backgroundService.GetGameBackgroundsAsync(CurrentGameKey);
            CanSwitchBackground = BackgroundImages.Count > 1;
            // 鸣潮、终末地、异环的接口一次只给一张背景，但那张多半是视频，
            // 只有一张时也要显示这一栏，否则没有地方暂停视频
            if (CanSwitchBackground || BackgroundImages.Any(x => x.Type is GameBackground.BACKGROUND_TYPE_VIDEO))
            {
                Border_SwitchBackgroundImage.Visibility = Visibility.Visible;
                GameBackground? currentBackground = await _backgroundService.GetSuggestedGameBackgroundAsync(CurrentGameKey);
                if (currentBackground != null && BackgroundImages.FirstOrDefault(x => x.Id == currentBackground.Id) is GameBackground current)
                {
                    currentBackgroundImageIndex = Math.Clamp(BackgroundImages.IndexOf(current), 0, BackgroundImages.Count - 1);
                    OnPropertyChanged(nameof(CurrentBackgroundImageIndex));
                    CanStopVideo = current.Type is GameBackground.BACKGROUND_TYPE_VIDEO;
                    if (CanStopVideo)
                    {
                        current.StopVideo = currentBackground.StopVideo;
                        StartStopButtonIcon = current.StopVideo ? PlayIcon : PauseIcon;
                    }
                }
            }
            else
            {
                Border_SwitchBackgroundImage.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize background image switcher {GameBiz}", CurrentGameBiz);
        }
    }


    private void ChangeBackgroundImageIndex(int index)
    {
        try
        {
            if (index < 0 || index >= BackgroundImages.Count)
            {
                return;
            }
            GameBackground current = BackgroundImages[index];
            WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage(current));
            CanStopVideo = current.Type is GameBackground.BACKGROUND_TYPE_VIDEO;
            if (CanStopVideo)
            {
                StartStopButtonIcon = current.StopVideo ? PlayIcon : PauseIcon;
            }
        }
        catch { }
    }


    private void Border_SwitchBackgroundImage_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        Border_SwitchBackgroundImage.Opacity = 1;
    }


    private void Border_SwitchBackgroundImage_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        Border_SwitchBackgroundImage.Opacity = 0;
    }


    int _switchBackgroundTotalDelta = 0;

    private void Border_SwitchBackgroundImage_PointerWheelChanged(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (BackgroundImages is not { Count: > 1 })
        {
            return;
        }
        int delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        _switchBackgroundTotalDelta += delta;
        // 索引越界时 ChangeBackgroundImageIndex 虽然不换图，但索引本身已经改了，
        // 之后的暂停按钮会拿越界的索引取背景，因此在这里就夹住
        if (_switchBackgroundTotalDelta <= -120)
        {
            CurrentBackgroundImageIndex = Math.Min(CurrentBackgroundImageIndex + 1, BackgroundImages.Count - 1);
            _switchBackgroundTotalDelta = 0;
        }
        else if (_switchBackgroundTotalDelta >= 120)
        {
            CurrentBackgroundImageIndex = Math.Max(CurrentBackgroundImageIndex - 1, 0);
            _switchBackgroundTotalDelta = 0;
        }
    }


    [RelayCommand]
    public void OpenBackgroundViewWindow()
    {
        try
        {
            new BackgroundViewWindow().Show();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open background view window.");
        }
    }


    [RelayCommand]
    private async Task CopyCurrentBackgroundImageAsync()
    {
        try
        {
            string? path = null;
            GameBackground? background = AppBackground.Current.CurrentGameBackground;
            if (background?.Type is GameBackground.BACKGROUND_TYPE_CUSTOM)
            {
                path = background.Background.Url;
            }
            else if (background?.Type is GameBackground.BACKGROUND_TYPE_VIDEO && !background.StopVideo)
            {
                string name = Path.GetFileName(background.Video.Url);
                path = BackgroundService.GetBgFilePath(name);
            }
            else if (background is not null)
            {
                string name = Path.GetFileName(background.Background.Url);
                path = BackgroundService.GetBgFilePath(name);
            }
            if (File.Exists(path))
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                ClipboardHelper.SetStorageItems(DataPackageOperation.Copy, file);
                InAppToast.MainWindow?.Information(Lang.Common_CopiedToClipboard);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Copy current background image {GameBiz}", CurrentGameBiz);
        }
    }


    [RelayCommand]
    private async Task SaveCurrentBackgroundImageAsync()
    {
        try
        {
            string? path = null;
            GameBackground? background = AppBackground.Current.CurrentGameBackground;
            if (background?.Type is GameBackground.BACKGROUND_TYPE_CUSTOM)
            {
                path = background.Background.Url;
            }
            else if (background?.Type is GameBackground.BACKGROUND_TYPE_VIDEO && !background.StopVideo)
            {
                string name = Path.GetFileName(background.Video.Url);
                path = BackgroundService.GetBgFilePath(name);
            }
            else if (background is not null)
            {
                string name = Path.GetFileName(background.Background.Url);
                path = BackgroundService.GetBgFilePath(name);
            }
            if (File.Exists(path))
            {
                var savePath = await FileDialogHelper.OpenSaveFileDialogAsync(this.XamlRoot, Path.GetFileName(path));
                if (!string.IsNullOrWhiteSpace(savePath))
                {
                    File.Copy(path, savePath, true);
                    var file = await StorageFile.GetFileFromPathAsync(savePath);
                    var options = new FolderLauncherOptions();
                    options.ItemsToSelect.Add(file);
                    await Launcher.LaunchFolderAsync(await file.GetParentAsync(), options);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save as current background image {GameBiz}", CurrentGameBiz);
        }
    }


    [RelayCommand]
    private void StartOrStopVideoBackground()
    {
        try
        {
            GameBackground current = BackgroundImages[CurrentBackgroundImageIndex];
            if (current.Type is GameBackground.BACKGROUND_TYPE_VIDEO)
            {
                current.StopVideo = !current.StopVideo;
                StartStopButtonIcon = current.StopVideo ? PlayIcon : PauseIcon;
                WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage(current));
            }
        }
        catch { }
    }


    #endregion



    #region Cloud Game


    private void CheckCloudGame()
    {
        try
        {
            // 云游戏是米哈游专属能力，其他游戏没有对应的 GameId
            if (!_providerRegistry.SupportsCapability(CurrentGameKey, GameCapability.CloudGame))
            {
                return;
            }
            Process? process = CloudGameService.GetCloudGameProcess(RequiredGameId);
            if (process is not null)
            {
                RunningGameService.AddRuninngGame(CurrentGameBiz, process);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check cloud game {GameBiz}", CurrentGameBiz);
        }
    }



    #endregion


}
