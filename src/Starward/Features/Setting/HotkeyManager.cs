using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Dispatching;
using Serilog;
using Starward.Features.PerformanceOverlay;
using Starward.Features.ScreenRecord;
using Starward.Features.Overlay;
using Starward.Helpers;
using System;
using System.Diagnostics;
using Vanara.PInvoke;

namespace Starward.Features.Setting;

internal static class HotkeyManager
{


    public static HotkeyInfo ShowMainWindow { get; private set; } = new HotkeyInfo(nameof(AppConfig.ShowMainWindowHotkey), nameof(AppConfig.EnableShowMainWindowHotkey), nameof(AppConfig.ShowMainWindowHotkeyGameRunningOnly), 44444, User32.HotKeyModifiers.MOD_ALT, User32.VK.VK_S);


    public static HotkeyInfo ScreenshotCapture { get; private set; } = new HotkeyInfo(nameof(AppConfig.ScreenshotCaptureHotkey), nameof(AppConfig.EnableScreenshotCaptureHotkey), null, 44445, User32.HotKeyModifiers.MOD_ALT, User32.VK.VK_D, defaultGameRunningOnly: true);


    /// <summary>
    /// 更新抽卡记录：在游戏里打开抽卡记录页后按下，相当于点抽卡页的「更新」。仅游戏运行时生效。
    /// </summary>
    public static HotkeyInfo UpdateGachaLog { get; private set; } = new HotkeyInfo(nameof(AppConfig.UpdateGachaLogHotkey), nameof(AppConfig.EnableUpdateGachaLogHotkey), null, 44446, User32.HotKeyModifiers.MOD_ALT, User32.VK.VK_G, defaultGameRunningOnly: true);


    /// <summary>
    /// 游戏录屏：按下开始录制，再按一次停止。仅游戏运行时生效。
    /// 不用 Alt + R：NVIDIA 和 AMD 的显卡软件默认占用它。
    /// </summary>
    public static HotkeyInfo ScreenRecord { get; private set; } = new HotkeyInfo(nameof(AppConfig.ScreenRecordHotkey), nameof(AppConfig.EnableScreenRecordHotkey), null, 44447, User32.HotKeyModifiers.MOD_ALT, User32.VK.VK_V, defaultGameRunningOnly: true);


    /// <summary>
    /// 即时回放：把后台缓冲的录像保存为文件。仅游戏运行时生效。
    /// 默认关闭：它的启用状态同时是后台录制的开关，见 <see cref="InstantReplayService"/>。
    /// </summary>
    public static HotkeyInfo InstantReplay { get; private set; } = new HotkeyInfo(nameof(AppConfig.InstantReplayHotkey), nameof(AppConfig.EnableInstantReplay), null, 44448, User32.HotKeyModifiers.MOD_ALT, User32.VK.VK_B, defaultGameRunningOnly: true, defaultEnabled: false);


    /// <summary>
    /// 性能监控：临时显示或隐藏游戏画面上的面板。仅游戏运行时生效。
    /// 默认关闭：它的启用状态同时是整个功能的开关，见 <see cref="PerformanceOverlayService"/>。
    /// </summary>
    public static HotkeyInfo PerformanceOverlay { get; private set; } = new HotkeyInfo(nameof(AppConfig.PerformanceOverlayHotkey), nameof(AppConfig.EnablePerformanceOverlay), null, 44449, User32.HotKeyModifiers.MOD_ALT, User32.VK.VK_P, defaultGameRunningOnly: true, defaultEnabled: false);


    /// <summary>
    /// 承载全局热键的窗口句柄。由 <see cref="Initialize"/> 一次性设定为系统托盘窗口，
    /// 之后设置页改键也一律注册到它上面。
    /// <para>
    /// 必须收口在这里：热键宿主一旦分裂（例如设置页改用主窗口句柄注册），主窗口关到托盘后热键就会失效，
    /// 且 <c>UnregisterHotKey</c> 会打在错误的窗口上，表现为「改完快捷键反而不灵」。
    /// </para>
    /// </summary>
    public static nint OwnerHandle { get; private set; }


    /// <summary>
    /// 热键宿主窗口所在线程（托盘窗口的 UI 线程）的调度器，由 <see cref="Initialize"/> 设定。
    /// <para>
    /// <c>RegisterHotKey</c> / <c>UnregisterHotKey</c> 只能在窗口所属线程调用：在别的线程注销会失败（1419）且热键仍留在系统里，
    /// 之后回到本线程再注册同一组合还会报「已被占用」（1409）。游戏退出检测跑在计时器线程，须经它转回来。
    /// </para>
    /// </summary>
    private static DispatcherQueue? _dispatcherQueue;


    /// <summary>全部全局热键，供初始化遍历。</summary>
    private static HotkeyInfo[] AllHotkeys => [ShowMainWindow, ScreenshotCapture, UpdateGachaLog, ScreenRecord, InstantReplay, PerformanceOverlay];


    /// <summary>
    /// 当前是否有本软件登记的游戏在运行（见 <see cref="RunningGameService"/>）。每次现读，不另存一份状态：
    /// 主窗口可能先于托盘窗口检测到游戏，那时热键还没初始化，初始化时照样能读到。
    /// </summary>
    private static bool IsGameRunning => RunningGameService.GetRunningGameCount() > 0;


    /// <summary>
    /// 指定热键是否启用（系统托盘菜单和快捷键设置页可逐个切换）。关闭时不向系统注册它，但按键配置保留。
    /// </summary>
    /// <param name="id">热键 Id，见 <see cref="GetHotkeyInfo"/>。</param>
    public static bool IsEnabled(int id)
    {
        return GetHotkeyInfo(id) is HotkeyInfo info && IsEnabled(info);
    }


    private static bool IsEnabled(HotkeyInfo info)
    {
        return AppConfig.GetValue(info.DefaultEnabled, info.EnabledConfigSetting);
    }


    /// <summary>
    /// 指定热键是否仅在游戏运行时生效：平时不向系统注册，本软件登记的游戏运行时才注册，全部退出后注销。
    /// </summary>
    /// <param name="id">热键 Id，见 <see cref="GetHotkeyInfo"/>。</param>
    public static bool IsGameRunningOnly(int id)
    {
        return GetHotkeyInfo(id) is HotkeyInfo info && IsGameRunningOnly(info);
    }


    private static bool IsGameRunningOnly(HotkeyInfo info)
    {
        return info.GameRunningOnlyConfigSetting is string configSetting
            ? AppConfig.GetValue(info.DefaultGameRunningOnly, configSetting)
            : info.DefaultGameRunningOnly;
    }


    /// <summary>
    /// 已启用的热键此刻是否该留在系统里：一直生效的总是；仅游戏运行时生效的要有游戏在跑。
    /// </summary>
    private static bool ShouldStayRegistered(HotkeyInfo info)
    {
        return !IsGameRunningOnly(info) || IsGameRunning;
    }


    /// <summary>
    /// 指定热键当前按键的可读文本（如 <c>Alt + D</c>），供托盘菜单等处展示。
    /// </summary>
    /// <param name="id">热键 Id，见 <see cref="GetHotkeyInfo"/>。</param>
    /// <returns>按键文本；未设置或已被删除时返回 <c>"—"</c>。</returns>
    public static string GetHotkeyText(int id)
    {
        if (GetHotkeyInfo(id) is HotkeyInfo info)
        {
            string? text = HotkeyInput.GetHotkeyText((uint)info.Modifiers, (uint)info.Key);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }
        // 用户在设置页删掉了按键：不本地化，一个破折号即可表达「未设置」
        return "—";
    }


    /// <summary>
    /// 供没有启用开关的设置页（截图、录屏）显示的快捷键说明：禁用时改为提示去哪里启用，否则改了按键也看不出不生效。
    /// </summary>
    /// <param name="id">热键 Id，见 <see cref="GetHotkeyInfo"/>。</param>
    /// <param name="description">启用时显示的说明。</param>
    public static string GetDescriptionOrDisabledTip(int id, string description)
    {
        return IsEnabled(id) ? description : string.Format(Lang.HotkeySetting_DisabledEnableOnPage0, Lang.SettingPage_KeyboardShortcuts);
    }


    /// <summary>
    /// 绑定热键宿主窗口，从配置载入各热键的按键，并在总开关打开时注册。由系统托盘窗口在构造时调用，幂等。
    /// </summary>
    /// <param name="ownerHandle">承载热键的窗口句柄，须与进程生命周期等长。</param>
    /// <param name="dispatcherQueue">该窗口所在 UI 线程的调度器，供从其他线程转回来注册/注销。</param>
    public static void Initialize(nint ownerHandle, DispatcherQueue dispatcherQueue)
    {
        if (OwnerHandle != 0)
        {
            return;
        }
        OwnerHandle = ownerHandle;
        _dispatcherQueue = dispatcherQueue;
        try
        {
            foreach (var item in AllHotkeys)
            {
                // 无论总开关是否打开都要载入按键：设置页要显示当前按键，重新打开开关时也直接用它注册
                LoadHotkeyFromConfig(item);
                RegisterAndReportFailure(item);
            }
            InstantReplayService.Update();
            PerformanceOverlayService.Update();
        }
        catch (Exception ex)
        {
            Debug.Write(ex);
        }
    }


    /// <summary>
    /// 单独启用/禁用某个全局热键：打开则按其已保存的按键注册，关闭则注销。配置随即持久化，
    /// 并发送 <see cref="HotkeyEnabledChangedMessage"/>。须在 UI 线程调用。
    /// </summary>
    /// <param name="id">热键 Id，见 <see cref="GetHotkeyInfo"/>。</param>
    /// <param name="enabled">是否启用。</param>
    public static void SetEnabled(int id, bool enabled)
    {
        if (GetHotkeyInfo(id) is not HotkeyInfo info || IsEnabled(info) == enabled)
        {
            return;
        }
        AppConfig.SetValue(enabled, info.EnabledConfigSetting);
        try
        {
            if (enabled)
            {
                RegisterAndReportFailure(info);
            }
            else
            {
                UnregisterHotkey(id);
            }
            Log.Information("Hotkey {name} {state}", info.ConfigSetting, enabled ? "enabled" : "disabled");
            if (id == InstantReplay.Id)
            {
                InstantReplayService.Update();
            }
            else if (id == PerformanceOverlay.Id)
            {
                if (enabled)
                {
                    // 关掉功能前可能用快捷键隐藏过，重新打开时要看得到
                    AppConfig.ShowPerformanceOverlay = true;
                }
                PerformanceOverlayService.Update();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Toggle hotkey {name} to {enabled}", info.ConfigSetting, enabled);
        }
        WeakReferenceMessenger.Default.Send(new HotkeyEnabledChangedMessage(id));
    }


    /// <summary>
    /// 设置可配置热键是否仅游戏运行时生效：持久化后立即按当前游戏状态注册或注销，无需重启。须在 UI 线程调用。
    /// </summary>
    /// <param name="id">热键 Id，见 <see cref="GetHotkeyInfo"/>。</param>
    /// <param name="gameRunningOnly">是否仅游戏运行时生效。</param>
    public static void SetGameRunningOnly(int id, bool gameRunningOnly)
    {
        if (GetHotkeyInfo(id) is not HotkeyInfo info || info.GameRunningOnlyConfigSetting is not string configSetting || IsGameRunningOnly(info) == gameRunningOnly)
        {
            return;
        }
        AppConfig.SetValue(gameRunningOnly, configSetting);
        Log.Information("Hotkey {name} game running only: {value}", info.ConfigSetting, gameRunningOnly);
        try
        {
            SyncRegistration(info);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Set hotkey {name} game running only to {value}", info.ConfigSetting, gameRunningOnly);
        }
    }


    /// <summary>
    /// 有游戏启动或全部退出后由 <see cref="RunningGameService"/> 调用，可在任意线程：
    /// 转到热键宿主线程，按那时是否有游戏在跑注册或注销「仅游戏运行时生效」的热键。
    /// </summary>
    public static void OnRunningGamesChanged()
    {
        // 一律排队，不在调用线程上直接做：退出检测在计时器线程（见 _dispatcherQueue）；
        // 调用方此时还持有自己的锁，排队也避免了在锁内调 Win32、弹提示，以及与 UI 线程互等。
        // 尚未初始化时不必处理，Initialize 会按那时的游戏状态注册。
        _dispatcherQueue?.TryEnqueue(() =>
        {
            foreach (var item in AllHotkeys)
            {
                if (!IsGameRunningOnly(item))
                {
                    continue;
                }
                try
                {
                    bool wasRegistered = item.IsRegistered;
                    SyncRegistration(item);
                    if (item.IsRegistered != wasRegistered)
                    {
                        Log.Information("Hotkey {name} {state} with running games", item.ConfigSetting, item.IsRegistered ? "registered" : "unregistered");
                    }
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Sync hotkey {name} with running games", item.ConfigSetting);
                }
            }
            InstantReplayService.Update();
            PerformanceOverlayService.Update();
        });
    }


    /// <summary>
    /// 按启用开关与游戏运行状态校正单个热键：该生效而未注册则注册（失败照常报），不该生效而已注册则注销。
    /// 须在热键宿主线程调用。
    /// </summary>
    private static void SyncRegistration(HotkeyInfo info)
    {
        if (IsEnabled(info) && ShouldStayRegistered(info))
        {
            if (!info.IsRegistered)
            {
                RegisterAndReportFailure(info);
            }
        }
        else if (info.IsRegistered)
        {
            UnregisterHotkey(info.Id);
        }
    }


    /// <summary>
    /// 从设置读出该热键的按键写入 <paramref name="item"/>；没有存过则用默认值。不做注册。
    /// </summary>
    private static void LoadHotkeyFromConfig(HotkeyInfo item)
    {
        User32.HotKeyModifiers modifiers = User32.HotKeyModifiers.MOD_NONE;
        User32.VK key = 0;
        string? hotkey = AppConfig.GetValue<string>(null, item.ConfigSetting);
        var mk = GetModifiersKey(hotkey);
        if (mk.HasValue)
        {
            if (HotkeyInput.IsHotkeyAvaliable((uint)mk.Value.Modifiers, (uint)mk.Value.Key))
            {
                modifiers = mk.Value.Modifiers;
                key = mk.Value.Key;
            }
        }
        else
        {
            modifiers = item.DefaultModifiers;
            key = item.DefaultKey;
        }
        item.Modifiers = modifiers;
        item.Key = key;
    }


    /// <summary>
    /// 按 <paramref name="item"/> 当前按键注册，失败时记日志并（有主窗口时）弹提示。
    /// </summary>
    private static void RegisterAndReportFailure(HotkeyInfo item)
    {
        Win32Error error = RegisterHotkey(item.Id, item.Modifiers, item.Key);
        if (error.Succeeded)
        {
            return;
        }
        string? hotkey = HotkeyInput.GetHotkeyText((uint)item.Modifiers, (uint)item.Key);
        // 仅托盘驻留时没有主窗口，InAppToast.MainWindow 为 null，提示会静默丢失，
        // 故一律记日志兜底；用户打开设置页时 InitializeHotkeyInput 也会把该项标成警告态。
        Log.Warning("Register hotkey {hotkey} failed: {error}", hotkey, error);
        if (error == Win32Error.ERROR_HOTKEY_ALREADY_REGISTERED)
        {
            InAppToast.MainWindow?.Warning(null, string.Format(Lang.HotkeyManager_TheShortcutKeys0IsAlreadyInUsePleaseModifyItInSettingsPage, hotkey), 0);
        }
        else
        {
            InAppToast.MainWindow?.Warning(null, string.Format(Lang.HotkeyManager_FailedToRegisterTheShortcutKeys0PleaseRetryInSettingsPage, hotkey), 0);
        }
    }



    /// <summary>
    /// 在热键宿主窗口（<see cref="OwnerHandle"/>）上注册指定热键，并持久化到设置。须在热键宿主线程调用。
    /// 设为仅游戏运行时生效而此刻没有游戏在跑时，只试注册一次检查冲突，成功即注销。
    /// </summary>
    /// <param name="id">热键 Id，见 <see cref="GetHotkeyInfo"/>。</param>
    /// <param name="modifiers">修饰键。</param>
    /// <param name="key">主键。</param>
    /// <returns>注册结果；宿主未就绪时返回 <see cref="Win32Error.ERROR_INVALID_WINDOW_HANDLE"/>。</returns>
    public static Win32Error RegisterHotkey(int id, User32.HotKeyModifiers modifiers, User32.VK key)
    {
        if (OwnerHandle == 0)
        {
            return Win32Error.ERROR_INVALID_WINDOW_HANDLE;
        }
        if (GetHotkeyInfo(id) is HotkeyInfo info)
        {
            if (info.IsRegistered)
            {
                return Win32Error.ERROR_SUCCESS;
            }

            if (modifiers == 0 && key == 0)
            {
                return Win32Error.ERROR_SUCCESS;
            }

            // 该热键被单独关掉：只把按键存下来，不向系统注册。用户在设置页改键仍然生效（重新打开时按新键注册），
            // 也不该因为「当前没启用」就报注册失败。
            if (!IsEnabled(info))
            {
                if (info.Modifiers != modifiers || info.Key != key)
                {
                    AppConfig.SetValue($"{(uint)modifiers}+{(uint)key}", info.ConfigSetting);
                }
                info.Modifiers = modifiers;
                info.Key = key;
                info.IsRegistered = false;
                info.Error = Win32Error.ERROR_SUCCESS;
                return Win32Error.ERROR_SUCCESS;
            }
            User32.RegisterHotKey(OwnerHandle, id, modifiers | User32.HotKeyModifiers.MOD_NOREPEAT, (uint)key);
            Win32Error error = Kernel32.GetLastError();
            // 仅游戏运行时生效而此刻没有游戏在跑：上面那次注册只为当场发现按键冲突，成功就立即注销。
            // 等到游戏启动时才报的话，提示多半被全屏游戏挡住，用户只会觉得快捷键没反应。
            bool keepRegistered = ShouldStayRegistered(info);
            if (error.Succeeded && !keepRegistered)
            {
                User32.UnregisterHotKey(OwnerHandle, id);
            }
            if (error.Succeeded && (info.Modifiers != modifiers || info.Key != key))
            {
                AppConfig.SetValue($"{(uint)modifiers}+{(uint)key}", info.ConfigSetting);
            }
            info.Modifiers = modifiers;
            info.Key = key;
            info.IsRegistered = error.Succeeded && keepRegistered;
            info.Error = error;
            return error;
        }
        else
        {
            return Win32Error.ERROR_BAD_ARGUMENTS;
        }
    }


    /// <summary>
    /// 从热键宿主窗口注销指定热键（保留其配置，供随后重新注册）。
    /// </summary>
    /// <param name="id">热键 Id。</param>
    public static Win32Error UnregisterHotkey(int id)
    {
        User32.UnregisterHotKey(OwnerHandle, id);
        Win32Error error = Kernel32.GetLastError();
        if (GetHotkeyInfo(id) is HotkeyInfo info)
        {
            info.IsRegistered = false;
            info.Error = Win32Error.ERROR_SUCCESS;
        }
        return error;
    }


    /// <summary>
    /// 注销指定热键并清空其配置（用户在设置页点了删除）。
    /// </summary>
    /// <param name="id">热键 Id。</param>
    public static Win32Error DeleteHotkey(int id)
    {
        User32.UnregisterHotKey(OwnerHandle, id);
        Win32Error error = Kernel32.GetLastError();
        if (GetHotkeyInfo(id) is HotkeyInfo info)
        {
            info.Modifiers = 0;
            info.Key = 0;
            info.IsRegistered = false;
            info.Error = Win32Error.ERROR_SUCCESS;
            AppConfig.SetValue("0", info.ConfigSetting);
        }
        return error;
    }


    public static void InitializeHotkeyInput(HotkeyInput hotkeyInput)
    {
        if (GetHotkeyInfo(hotkeyInput.HotkeyId) is HotkeyInfo info)
        {
            hotkeyInput.SetHotkey((uint)info.Modifiers, (uint)info.Key);
            hotkeyInput.State = info.Error.Succeeded ? HoykeyInputState.None : HoykeyInputState.Warning;
        }
    }


    /// <summary>
    /// 用户在输入框里改完按键后注册新按键，并在输入框上显示成功或警告；按键冲突或注册失败时弹提示。
    /// </summary>
    /// <param name="hotkeyInput">改键的输入框。</param>
    /// <param name="e">改键结果。</param>
    public static void ApplyEditedHotkey(HotkeyInput hotkeyInput, HotkeyEditFinishedEventArg e)
    {
        if (!e.HotkeyAvaliable)
        {
            return;
        }
        Win32Error error = RegisterHotkey(e.HotkeyId, (User32.HotKeyModifiers)e.fsModifiers, (User32.VK)e.Key);
        if (!e.HotkeyChanged)
        {
            if (GetHotkeyInfo(e.HotkeyId)?.Error.Failed ?? false)
            {
                hotkeyInput.State = HoykeyInputState.Warning;
            }
            return;
        }
        if (error.Succeeded)
        {
            hotkeyInput.State = HoykeyInputState.Success;
            return;
        }
        string? hotkey = HotkeyInput.GetHotkeyText(e.fsModifiers, (uint)e.Key);
        string message = error == Win32Error.ERROR_HOTKEY_ALREADY_REGISTERED
            ? Lang.HotkeyManager_TheShortcutKeys0IsAlreadyInUse
            : Lang.HotkeyManager_FailedToRegisterTheShortcutKeys0;
        InAppToast.MainWindow?.Warning(null, string.Format(message, hotkey));
        hotkeyInput.State = HoykeyInputState.Warning;
    }


    private static (User32.HotKeyModifiers Modifiers, User32.VK Key)? GetModifiersKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (value.Trim() is "0")
        {
            return (0, 0);
        }
        string[] splits = value.Split('+');
        if (splits.Length == 2)
        {
            if (uint.TryParse(splits[0].Trim(), out uint modifiers) && uint.TryParse(splits[1].Trim(), out uint key))
            {
                return ((User32.HotKeyModifiers)modifiers, (User32.VK)key);
            }
        }
        return null;
    }




    public static HotkeyInfo? GetHotkeyInfo(int id)
    {
        return id switch
        {
            44444 => ShowMainWindow,
            44445 => ScreenshotCapture,
            44446 => UpdateGachaLog,
            44447 => ScreenRecord,
            44448 => InstantReplay,
            44449 => PerformanceOverlay,
            _ => null,
        };
    }




    public class HotkeyInfo
    {

        /// <summary>按键配置在 <see cref="AppConfig"/> 中的键名（形如 <c>"{modifiers}+{key}"</c>）。</summary>
        public string ConfigSetting { get; init; }

        /// <summary>「是否启用」配置在 <see cref="AppConfig"/> 中的键名，没有存过时用 <see cref="DefaultEnabled"/>。</summary>
        public string EnabledConfigSetting { get; init; }

        /// <summary>「是否启用」的默认值。</summary>
        public bool DefaultEnabled { get; init; }

        /// <summary>「是否仅游戏运行时生效」配置的键名；为 null 时不可配置，固定使用 <see cref="DefaultGameRunningOnly"/>。</summary>
        public string? GameRunningOnlyConfigSetting { get; init; }

        /// <summary>「是否仅游戏运行时生效」的默认值；不可配置时为固定值。</summary>
        public bool DefaultGameRunningOnly { get; init; }

        public int Id { get; init; }

        public User32.HotKeyModifiers Modifiers { get; set; }

        public User32.VK Key { get; set; }

        public bool IsRegistered { get; set; }

        public Win32Error Error { get; set; }

        public User32.HotKeyModifiers DefaultModifiers { get; init; }

        public User32.VK DefaultKey { get; init; }


        public HotkeyInfo(string configSetting, string enabledConfigSetting, string? gameRunningOnlyConfigSetting, int id, User32.HotKeyModifiers defaultModifiers, User32.VK defaultKey, bool defaultGameRunningOnly = false, bool defaultEnabled = true)
        {
            ConfigSetting = configSetting;
            EnabledConfigSetting = enabledConfigSetting;
            GameRunningOnlyConfigSetting = gameRunningOnlyConfigSetting;
            Id = id;
            DefaultModifiers = defaultModifiers;
            DefaultKey = defaultKey;
            DefaultGameRunningOnly = defaultGameRunningOnly;
            DefaultEnabled = defaultEnabled;
        }


    }





}
