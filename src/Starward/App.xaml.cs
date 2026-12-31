using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Starward.Core;
using Starward.Features.GameSelector;
using Starward.Features.GameRecord;
using Starward.Features.Notification;
using Starward.Features.GamepadControl;
using Starward.Features.Overlay;
using Starward.Features.PerformanceOverlay;
using Starward.Features.ScreenRecord;
using Starward.Features.Setting;
using Starward.Features.Startup;
using Starward.Features.Update;
using Starward.Features.UrlProtocol;
using Starward.Features.ViewHost;
using Starward.RPC;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;


namespace Starward;

/// <summary>
/// WinUI 应用程序入口类，负责应用生命周期、单实例管理、启动参数分发与全局异常日志记录。
/// </summary>
public partial class App : Application
{

    /// <summary>
    /// 当前 UI 线程的 <see cref="DispatcherQueue"/>，用于将跨实例激活事件调度回主线程。
    /// </summary>
    private readonly DispatcherQueue _uiDispatcherQueue;

    /// <summary>
    /// 获取当前 <see cref="App"/> 实例（强类型封装 <see cref="Application.Current"/>）。
    /// </summary>
    public static new App Current => (App)Application.Current;


    /// <summary>
    /// 初始化应用程序：加载 XAML 资源、设置默认主题、注册全局异常处理。
    /// </summary>
    public App()
    {
        this.InitializeComponent();
        RequestedTheme = ApplicationTheme.Dark;
        _uiDispatcherQueue = DispatcherQueue.GetForCurrentThread();
        UnhandledException += App_UnhandledException;
    }


    /// <summary>
    /// 全局未处理异常处理器，将崩溃信息及附加数据写入日志文件。
    /// </summary>
    /// <param name="sender">事件源（<see cref="Application"/>）。</param>
    /// <param name="e">未处理异常事件参数，包含 <see cref="Microsoft.UI.Xaml.UnhandledExceptionEventArgs.Exception"/>。</param>
    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        WriteCrashLog("App Crash", e.Exception);
    }


    /// <summary>
    /// 将未处理的异常及附加数据写入日志文件，日志服务还没建好时也能用。
    /// </summary>
    /// <param name="title">这条记录的标题，用来区分异常来源。</param>
    /// <param name="exception">未处理的异常。</param>
    internal static void WriteCrashLog(string title, Exception exception)
    {
        // 优先使用 AppConfig 中已配置的日志路径，否则回退到 LocalAppData\Moonward\log
        string logFile = AppConfig.LogFile;
        if (string.IsNullOrWhiteSpace(logFile))
        {
            string logFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moonward", "log");
            Directory.CreateDirectory(logFolder);
            logFile = Path.Combine(logFolder, $"Moonward_{DateTime.Now:yyMMdd}.log");
        }

        // 组装崩溃日志：时间戳、异常堆栈、Exception.Data 中的键值对
        var sb = new StringBuilder();
        sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {title}:");
        sb.AppendLine(exception.ToString());
        if (exception.Data.Count > 0)
        {
            foreach (DictionaryEntry item in exception.Data)
            {
                sb.AppendLine($"{item.Key}: {item.Value}");
            }
        }

        // 以追加模式写入日志，允许其他进程并发读取或删除
        using var fs = File.Open(logFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        using var sw = new StreamWriter(fs);
        sw.Write(sb);
    }


    /// <summary>
    /// 应用启动入口。启动途中出错时写日志并退出。
    /// </summary>
    /// <param name="launchArgs">启动激活事件参数（WinUI 框架传入，本方法未使用）。</param>
    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs launchArgs)
    {
        try
        {
            await LaunchAsync();
        }
        catch (Exception ex)
        {
            // 不能留给 UIThreadSynchronizationContext：它写完日志会让程序继续运行，
            // 而这时窗口和托盘可能都没建成，会剩下一个看不见、又占着单实例的进程
            WriteCrashLog("App Crash", ex);
            ProcessExitHelper.ExitImmediately(1);
        }
    }


    /// <summary>
    /// 解析命令行参数，处理测试/特殊启动模式，并确保单实例运行。
    /// </summary>
    private async Task LaunchAsync()
    {
        // 去掉可执行文件路径，仅保留用户传入的参数，那么args[0]为第一个参数
        string[] args = Environment.GetCommandLineArgs().Skip(1).ToArray();

        // 开发/调试：moonward://test/ 调试窗口。须在环境初始化（及 DI 容器构建）之前处理，以跳过
        // 数据目录选择/迁移等副作用，故此分支不进入下方的启动处理器职责链。
        if (args is [var first, ..] && first.StartsWith(StartupVerbs.TestUrlProtocolPrefix, StringComparison.OrdinalIgnoreCase))
        {
            new TestUrlProtocolWindow().Activate();
            return;
        }

        // 环境检查：数据目录、配置、服务等初始化
        await AppConfig.CheckEnviromentAsync();

        // 便携目录挪过之后，把仍启用的开机启动项路径改到当前 exe；用户已删除/禁用则不动
        AutoStartService.RepairIfNeeded();

        // 特殊启动模式（rpc / playtime / startgame / moonward://）：交由启动处理器职责链分发；若已接管则直接返回。
        // 「启动游戏」类模式在没有常驻实例时会返回 Continue，由下方转为常驻托盘实例（见 GameLaunchStartupCoordinator）。
        var context = new StartupContext(args);
        if (await DispatchStartupAsync(context))
        {
            return;
        }

        // 单实例：注册 main 键，非当前实例时将激活重定向到已运行实例并退出
        instance = AppInstance.GetCurrent();
        instance.Activated += AppInstance_Activated;

        var main = AppInstance.FindOrRegisterForKey("main");
        if (!main.IsCurrent)
        {
            // 竞态兜底：两个快捷方式几乎同时启动时，抢注失败的一方把已拉起的游戏改用 IPC 通知给胜出者，
            // 且不重定向激活（用户只想开游戏，不该被弹出主窗口）
            if (context.LaunchedGame is { } lost)
            {
                ResidentInstanceMessenger.NotifyGameStarted(lost.Biz, lost.Process.Id);
                ProcessExitHelper.ExitImmediately(0);
            }
            await main.RedirectActivationToAsync(instance.GetActivatedEventArgs());
            ProcessExitHelper.ExitImmediately(0);
        }

        // 安装之前下载好、还没装上的更新（装时会按原参数重启）。启动游戏时不装：刚拉起的时长记录进程可能还没注册，
        // 会被 Update.exe 一并结束
        if (!context.IsGameLaunchRequest)
        {
            AppConfig.GetService<UpdateService>().ApplyPendingUpdateOnStartup(args);
        }

        // 仅驻留系统托盘、不显示主窗口：--hide（开机静默启动），或本次是快捷方式/命令行启动游戏。
        // 后者恒定常驻，让全局热键、手柄与 GameBar 引导键接管有一个知道「游戏正在跑」的宿主。
        if (args.Contains(StartupVerbs.Hide) || context.IsGameLaunchRequest)
        {
            m_SystemTrayWindow = new SystemTrayWindow();
            if (context.LaunchedGame is { } launched)
            {
                RunningGameService.AddRuninngGame(launched.Biz, launched.Process);
            }
        }
        else
        {
            m_MainWindow = new MainWindow();
            m_MainWindow.Activate();
            if (context.CalendarTarget is { } calendar)
            {
                OpenActivityCalendar(calendar);
            }
        }
    }


    /// <summary>
    /// 按注册顺序运行启动处理器职责链（<see cref="IStartupHandler"/>），分发 rpc / playtime /
    /// startgame / moonward:// 等特殊启动模式。命中 <see cref="StartupOutcome.Exit"/> 的处理器在此处
    /// 统一终止进程，各处理器自身不再负责进程生命周期。
    /// </summary>
    /// <param name="context">本次启动的命令行上下文。</param>
    /// <returns>若已被某处理器接管（进程即将退出）则返回 <see langword="true"/>；否则返回 <see langword="false"/> 以继续正常启动。</returns>
    private static async Task<bool> DispatchStartupAsync(StartupContext context)
    {
        foreach (IStartupHandler handler in AppConfig.GetService<IEnumerable<IStartupHandler>>())
        {
            if (!handler.CanHandle(context))
            {
                continue;
            }
            if (await handler.HandleAsync(context) is StartupOutcome.Exit)
            {
                ProcessExitHelper.ExitImmediately(context.ExitCode);
                return true; // 不可达：进程已经结束
            }
            // Continue：已识别但放行（例如未注册的 moonward:// 主机名），继续询问后续处理器
        }
        return false;
    }



    /// <summary>
    /// 当前进程的 <see cref="AppInstance"/>，用于单实例注册与跨实例激活重定向。
    /// </summary>
    private AppInstance instance;

    /// <summary>游戏切换、主窗口初始化完成后，携带角色和批次进入工具箱。</summary>
    /// <param name="target">活动通知目标。</param>
    internal static void OpenActivityCalendar(ActivityCalendarTarget target)
    {
        WeakReferenceMessenger.Default.Send(new MainViewNavigateMessage(typeof(GameRecordPage), target));
    }


    /// <summary>
    /// 主窗口实例；可能为 <see langword="null"/>（例如仅以 --hide 启动托盘时）。
    /// </summary>
    private MainWindow m_MainWindow;

    /// <summary>
    /// 系统托盘窗口实例；仅在 --hide 启动或需要后台驻留时创建。
    /// </summary>
    private SystemTrayWindow m_SystemTrayWindow;



    /// <summary>
    /// 确保主窗口已创建、激活并显示。若窗口不存在则懒加载创建。
    /// </summary>
    public void EnsureMainWindow()
    {
        m_MainWindow ??= new MainWindow();
        m_MainWindow.Activate();
        m_MainWindow.Show();
    }


    /// <summary>
    /// 打开主窗口并切到指定游戏（点击系统通知时）。主窗口还没建时先改写「当前游戏」设置，建好后游戏选择器按它初始化；
    /// 已建好时发 <see cref="SelectGameBizMessage"/> 让游戏选择器切换。
    /// </summary>
    /// <param name="biz">要切到的游戏区服；为空或无法识别时只打开主窗口。</param>
    public void EnsureMainWindow(GameBiz? biz)
    {
        if (biz is { } target && target.IsKnown())
        {
            if (m_MainWindow is null)
            {
                AppConfig.CurrentGameBiz = SelectGameBizMessage.ResolveTarget(AppConfig.CurrentGameBiz, target);
            }
            else
            {
                WeakReferenceMessenger.Default.Send(new SelectGameBizMessage(target));
            }
        }
        EnsureMainWindow();
    }


    /// <summary>
    /// 确保系统托盘窗口已创建。若窗口不存在则懒加载创建（不主动显示主窗口）。
    /// </summary>
    public void EnsureSystemTray()
    {
        m_SystemTrayWindow ??= new SystemTrayWindow();
    }



    /// <summary>
    /// 单实例激活回调：当其他实例将激活重定向到本进程时，在 UI 线程上显示主窗口。
    /// </summary>
    /// <param name="sender">事件源（<see cref="AppInstance"/>）。</param>
    /// <param name="e">激活参数，包含启动来源与附带数据。</param>
    private void AppInstance_Activated(object? sender, AppActivationArguments e)
    {
        _uiDispatcherQueue.TryEnqueue(EnsureMainWindow);
    }



    /// <summary>
    /// 在所有已注册的 <see cref="AppInstance"/> 中按 key 查找对应实例。
    /// </summary>
    /// <param name="key">实例注册键（如 "main"）。</param>
    /// <returns>匹配的 <see cref="AppInstance"/>；未找到时返回 <see langword="null"/>。</returns>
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



    /// <summary>
    /// 退出应用程序：恢复手柄引导键设置，安排已下载更新的静默安装，关闭主窗口与托盘窗口，并终止应用进程。
    /// </summary>
    public new void Exit()
    {
        Exit(applyPendingUpdate: true);
    }


    /// <summary>
    /// 退出应用程序：恢复手柄引导键设置，可选地安排已下载更新的静默安装，关闭主窗口与托盘窗口，并终止应用进程。
    /// </summary>
    /// <param name="applyPendingUpdate">
    /// 为 <see langword="true"/> 时，若已下载更新则让 Velopack 在进程退出后静默安装（不重启）。
    /// 调用方即将自行拉起新进程时应传 <see langword="false"/>，避免与新实例争用 <c>current\</c>。
    /// </param>
    public void Exit(bool applyPendingUpdate)
    {
        GamepadController.RestoreGamepadGuideButtonOnExit();
        ScreenRecordService.StopOnExit();
        InstantReplayService.StopOnExit();
        PerformanceOverlayService.StopOnExit();
        if (applyPendingUpdate)
        {
            try
            {
                AppConfig.GetService<UpdateService>().ApplySilentlyOnExit();
            }
            catch
            {
                // 退出路径不因更新失败而中断
            }
        }
        m_MainWindow?.Close();
        m_SystemTrayWindow?.Close();
        EnsureProcessExited();
        Application.Current.Exit();
    }


    /// <summary>
    /// 退出后进程迟迟没有结束时强制结束。托盘图标这时已经没了，用户只能去任务管理器里关；
    /// 进程不结束，单实例和等待安装的更新也会一直被占着。
    /// </summary>
    private static void EnsureProcessExited()
    {
        // 后台线程不会拖住正常退出：进程按时结束时它跟着消失
        new Thread(static () =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(10));
            try
            {
                AppConfig.GetLogger<App>().LogWarning("Process is still running 10 seconds after exit, kill it.");
            }
            catch { }
            // 不用 Environment.Exit：它要等各模块清理完，卡住的可能正是这一步
            Process.GetCurrentProcess().Kill();
        })
        { IsBackground = true }.Start();
    }



}