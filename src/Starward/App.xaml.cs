using Microsoft.Extensions.Configuration;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Starward.Core;
using Starward.Core.Games;
using Starward.Core.HoYoPlay;
using Starward.Features.Database;
using Starward.Features.GameLauncher;
using Starward.Features.GamepadControl;
using Starward.Features.UrlProtocol;
using Starward.Features.ViewHost;
using Starward.RPC;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Timers;


namespace Starward;

public partial class App : Application
{

    private readonly DispatcherQueue _uiDispatcherQueue;

    private readonly Timer _gcTimer = new(TimeSpan.FromSeconds(60));

    public static new App Current => (App)Application.Current;


    public App()
    {
        this.InitializeComponent();
        RequestedTheme = ApplicationTheme.Dark;
        _uiDispatcherQueue = DispatcherQueue.GetForCurrentThread();
        UnhandledException += App_UnhandledException;
        _gcTimer.Elapsed += (_, _) => GC.Collect();
    }


    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        string logFile = AppConfig.LogFile;
        if (string.IsNullOrWhiteSpace(logFile))
        {
            string logFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Starward", "log");
            Directory.CreateDirectory(logFolder);
            logFile = Path.Combine(logFolder, $"Starward_{DateTime.Now:yyMMdd}.log");
        }
        var sb = new StringBuilder();
        sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] App Crash:");
        sb.AppendLine(e.Exception.ToString());
        if (e.Exception.Data.Count > 0)
        {
            foreach (DictionaryEntry item in e.Exception.Data)
            {
                sb.AppendLine($"{item.Key}: {item.Value}");
            }
        }
        using var fs = File.Open(logFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        using var sw = new StreamWriter(fs);
        sw.Write(sb);
    }


    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs _)
    {
        string[] args = Environment.GetCommandLineArgs().Skip(1).ToArray();

        if (args.Length > 0 && args[0].ToLower().StartsWith("starward://test/"))
        {
            new TestUrlProtocolWindow().Activate();
            return;
        }

        await AppConfig.CheckEnviromentAsync();

        if (args.Length > 0 && await HandleStartupAsync(args))
        {
            return;
        }

        instance = AppInstance.GetCurrent();
        instance.Activated += AppInstance_Activated;

        var main = AppInstance.FindOrRegisterForKey("main");
        if (!main.IsCurrent)
        {
            await main.RedirectActivationToAsync(instance.GetActivatedEventArgs());
            Environment.Exit(0);
        }
        if (Environment.GetCommandLineArgs().Contains("--hide"))
        {
            m_SystemTrayWindow = new SystemTrayWindow();
        }
        else
        {
            m_MainWindow = new MainWindow();
            m_MainWindow.Activate();
        }
    }


    private async Task<bool> HandleStartupAsync(string[] args)
    {
        IConfiguration config = new ConfigurationBuilder().AddCommandLine(args).Build();
        if (args[0].ToLower() is "rpc")
        {
            RpcRunner.Run(args);
            Environment.Exit(0);
        }
        if (args[0].ToLower() is "playtime")
        {
            int pid = config.GetValue<int>("pid");
            GameBiz biz = (GameBiz)config.GetValue<string>("biz");
            if (pid > 0)
            {
                var playtime = AppConfig.GetService<Features.PlayTime.PlayTimeRecordService>();
                await playtime.LogPlayTimeAsync(biz, pid);
            }
            Environment.Exit(0);
        }

        if (args[0].ToLower() is "startgame")
        {
            // 用 GameKeyResolver 解析，非米哈游游戏也能从命令行启动
            if (GameKeyResolver.Resolve(config.GetValue<string>("biz")) is GameKey key)
            {
                await AppConfig.GetService<GameLauncherService>().StartGameAsync(key);
            }
            Environment.Exit(0);
        }

        if (args[0].ToLower().StartsWith("starward://"))
        {
            if (await UrlProtocolService.HandleUrlProtocolAsync(args[0]))
            {
                Environment.Exit(0);
            }
        }

        return false;
    }



    private AppInstance instance;

    private MainWindow m_MainWindow;

    private SystemTrayWindow m_SystemTrayWindow;



    public void EnsureMainWindow()
    {
        if (_exiting)
        {
            return;
        }
        m_MainWindow ??= new MainWindow();
        m_MainWindow.Activate();
        m_MainWindow.Show();
    }


    public void EnsureSystemTray()
    {
        m_SystemTrayWindow ??= new SystemTrayWindow();
    }



    private void AppInstance_Activated(object? sender, AppActivationArguments e)
    {
        _uiDispatcherQueue.TryEnqueue(EnsureMainWindow);
    }



    public static AppInstance? FindInstanceForKey(string key)
    {
        foreach (var item in AppInstance.GetInstances())
        {
            if (item.Key == key)
            {
                return item;
            }
        }
        return null;
    }



    private bool _exiting;


    /// <summary>
    /// 退出应用。从主窗口还是系统托盘退出都走这里，才都会自动备份数据库。
    /// </summary>
    /// <param name="skipBackup">即将重启到新的进程，跳过备份立即退出</param>
    public async void Exit(bool skipBackup = false)
    {
        if (_exiting)
        {
            return;
        }
        _exiting = true;
        try
        {
            GamepadController.RestoreGamepadGuideButtonForGameBar();
            m_MainWindow?.Close();
            if (!skipBackup)
            {
                // 托盘窗口要留到备份完再关：最后一个窗口关闭后消息循环就结束了，备份会被中途切断
                m_SystemTrayWindow?.RemoveTrayIcon();
                // 备份期间再次打开 Starward 时，让新的进程自己启动，不要转到这个正在退出的进程
                AppInstance.GetCurrent().UnregisterKey();
                await Task.WhenAny(Task.Run(DatabaseService.AutoBackupToAppData), Task.Delay(TimeSpan.FromSeconds(30)));
            }
            m_SystemTrayWindow?.Close();
        }
        catch { }
        Application.Current.Exit();
    }



}
