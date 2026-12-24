using Microsoft.Win32;
using SharpGameInput.V0;
using Starward.Features.Overlay;
using Starward.Features.PerformanceOverlay;
using Starward.Features.ScreenRecord;
using Starward.Features.Screenshot;
using Starward.Features.ViewHost;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Windows.System;
using WindowsInput;

namespace Starward.Features.GamepadControl;

internal static class GamepadController
{

    private static IGameInput? _gameInput;

    private static InputSimulator _inputSimulator;

    private static Microsoft.UI.Dispatching.DispatcherQueue _dispatcherQueue;

    private static System.Timers.Timer _inputLoopTimer;

    public static IGameInput? GameInputInstance => _gameInput;


    /// <summary>
    /// 按设置开启手柄增强。已初始化过时只重新启用，不会重复注册回调（重复注册会让每次按键触发多次）。
    /// </summary>
    /// <param name="dispatcherQueue">UI 线程调度器，为 null 时取当前线程的。</param>
    public static void Initialize(Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue = null)
    {
        try
        {
            Enabled = true;
            if (Initialized)
            {
                UpdateGuideButtonTakeover();
                DeviceOrEnableChanged();
                return;
            }
            _dispatcherQueue ??= dispatcherQueue ?? Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            bool win11 = Environment.OSVersion.Version.Build >= 22000;
            string GameInputRedist = Path.Combine(Environment.SystemDirectory, "GameInputRedist.dll");
            if (File.Exists(GameInputRedist))
            {
                GameInputRedistInstalled = true;
                if (Version.TryParse(FileVersionInfo.GetVersionInfo(GameInputRedist).FileVersion, out var version))
                {
                    if (version.Major < 1)
                    {
                        GameInputRedistOutdate = true;
                        return;
                    }
                }
            }
            if (!win11 && !GameInputRedistInstalled)
            {
                NeedInstallGameInputRedist = true;
                return;
            }
            if (SharpGameInput.GameInput.CreateV0(out _gameInput))
            {
                _inputSimulator = new InputSimulator();
                _inputLoopTimer = new System.Timers.Timer(16);
                _inputLoopTimer.Elapsed += _inputLoopTimer_Elapsed;
                _gameInput.RegisterDeviceCallback(null, GameInputKind.Gamepad,
                                                  GameInputDeviceStatus.NoStatus | GameInputDeviceStatus.Connected,
                                                  GameInputEnumerationKind.BlockingEnumeration,
                                                  null, GameInputDeviceCallback, out _, out _);
                _gameInput.RegisterSystemButtonCallback(null, GameInputSystemButtons.Guide | GameInputSystemButtons.Share,
                                                        null, GameInputSystemButtonCallback, out _, out _);
                if (SharpGameInput.GameInput.TryCast(_gameInput, out SharpGameInput.V2.IGameInput? gameInputV2))
                {
                    using (gameInputV2)
                    {
                        gameInputV2.SetFocusPolicy(SharpGameInput.V2.GameInputFocusPolicy.EnableBackgroundInput
                                                   | SharpGameInput.V2.GameInputFocusPolicy.EnableBackgroundGuideButton
                                                   | SharpGameInput.V2.GameInputFocusPolicy.EnableBackgroundShareButton);
                    }
                }
                EnableGamepadSimulateInput = AppConfig.EnableGamepadSimulateInput;
                Initialized = true;
                UpdateGuideButtonTakeover();
                DeviceOrEnableChanged();
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Initialize GamepadController failed");
        }
    }



    /// <summary>关闭手柄增强：按键不再触发动作，并把导航键还给 Xbox Game Bar。</summary>
    public static void Disable()
    {
        Enabled = false;
        RestoreGamepadGuideButtonOnExit();
        DeviceOrEnableChanged();
    }


    /// <summary>手柄增强是否开启。GameInput 的回调注册后不注销，关闭期间收到的按键靠它忽略。</summary>
    public static bool Enabled { get; private set; }


    public static bool Initialized { get; private set; }


    public static bool NeedInstallGameInputRedist { get; private set; }

    public static bool GameInputRedistInstalled { get; private set; }

    public static bool GameInputRedistOutdate { get; private set; }


    public static bool EnableGamepadSimulateInput { get; set { field = value; DeviceOrEnableChanged(); UpdateGuideButtonTakeover(); } }


    public static bool GamepadConnected { get; set { field = value; DeviceOrEnableChanged(); } }


    /// <summary>读取实际生效的动作。</summary>
    /// <param name="mapping">手柄操作。</param>
    private static GamepadButtonAction GetAction(GamepadButtonMapping mapping)
    {
        // 开启模拟输入时，长按导航键固定用来打开主窗口
        return mapping == GamepadButtonMapping.GuideLongPress && EnableGamepadSimulateInput ? GamepadButtonAction.None : mapping.Action;
    }


    /// <summary>手柄增强开启时，是否有按键设为了这个动作。</summary>
    /// <param name="action">动作。</param>
    public static bool IsActionMapped(GamepadButtonAction action)
    {
        return Enabled && Initialized
               && (GetAction(GamepadButtonMapping.GuidePress) == action
                   || GetAction(GamepadButtonMapping.GuideDoublePress) == action
                   || GetAction(GamepadButtonMapping.GuideLongPress) == action
                   || GetAction(GamepadButtonMapping.SharePress) == action);
    }


    private static void DeviceOrEnableChanged()
    {
        if (!Initialized)
        {
            return;
        }
        if (Enabled && GamepadConnected && EnableGamepadSimulateInput)
        {
            Start();
        }
        else
        {
            Stop();
        }
    }


    public static void Start()
    {
        _inputLoopTimer.Start();
    }


    public static void Stop()
    {
        _inputLoopTimer.Stop();
        _simulateInputEnabled = false;
        HideSimulateInputTipsWindow();
    }



    #region Key Maps


    private static bool GetKeyMaps(string? value, out string keysTextOrErrorKey, out List<VirtualKeyCode> modifiers, out List<VirtualKeyCode> keysList)
    {
        keysTextOrErrorKey = "";
        modifiers = new();
        keysList = new();
        string[] keys = value?.Split(" ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
        foreach (string key in keys)
        {
            if (KeyNameToVirtualKey.TryGetValue(key.ToUpper(), out VirtualKey vk))
            {
                if (vk is VirtualKey.Shift or VirtualKey.Control or VirtualKey.Menu or VirtualKey.LeftWindows)
                {
                    modifiers.Add((VirtualKeyCode)vk);
                }
                else
                {
                    keysList.Add((VirtualKeyCode)vk);
                }
            }
            else
            {
                keysTextOrErrorKey = key;
                return false;
            }
        }
        keysTextOrErrorKey = string.Join(" ", modifiers.Concat(keysList).Select(x => VirtualKeyToKeyName.GetValueOrDefault((VirtualKey)x)));
        return true;
    }


    /// <summary>检查并保存映射的键盘按键，有无法识别的按键时不保存。</summary>
    /// <param name="mapping">手柄操作。</param>
    /// <param name="value">用空格分隔的按键文本。</param>
    /// <param name="errorKey">无法识别的按键。</param>
    /// <returns>是否已保存。</returns>
    public static bool TrySetMapKeys(GamepadButtonMapping mapping, string? value, [NotNullWhen(false)] out string? errorKey)
    {
        if (GetKeyMaps(value, out string keysTextOrErrorKey, out _, out _))
        {
            mapping.KeysText = keysTextOrErrorKey;
            errorKey = null;
            return true;
        }
        errorKey = keysTextOrErrorKey;
        return false;
    }



    public static readonly Dictionary<string, VirtualKey> KeyNameToVirtualKey = new()
    {
        ["SHIFT"] = VirtualKey.Shift,
        ["CTRL"] = VirtualKey.Control,
        ["CONTROL"] = VirtualKey.Control,
        ["ALT"] = VirtualKey.Menu,
        ["MENU"] = VirtualKey.Menu,
        ["WIN"] = VirtualKey.LeftWindows,
        ["WINDOW"] = VirtualKey.LeftWindows,
        ["WINDOWS"] = VirtualKey.LeftWindows,

        ["INS"] = VirtualKey.Insert,
        ["INSERT"] = VirtualKey.Insert,
        ["DEL"] = VirtualKey.Delete,
        ["DELETE"] = VirtualKey.Delete,
        ["HOME"] = VirtualKey.Home,
        ["END"] = VirtualKey.End,
        ["PAGEUP"] = VirtualKey.PageUp,
        ["PGUP"] = VirtualKey.PageUp,
        ["PAGEDOWN"] = VirtualKey.PageDown,
        ["PGDN"] = VirtualKey.PageDown,
        ["←"] = VirtualKey.Left,
        ["↑"] = VirtualKey.Up,
        ["→"] = VirtualKey.Right,
        ["↓"] = VirtualKey.Down,
        ["LEFT"] = VirtualKey.Left,
        ["UP"] = VirtualKey.Up,
        ["RIGHT"] = VirtualKey.Right,
        ["DWON"] = VirtualKey.Down,

        ["0"] = VirtualKey.Number0,
        ["1"] = VirtualKey.Number1,
        ["2"] = VirtualKey.Number2,
        ["3"] = VirtualKey.Number3,
        ["4"] = VirtualKey.Number4,
        ["5"] = VirtualKey.Number5,
        ["6"] = VirtualKey.Number6,
        ["7"] = VirtualKey.Number7,
        ["8"] = VirtualKey.Number8,
        ["9"] = VirtualKey.Number9,

        ["A"] = VirtualKey.A,
        ["B"] = VirtualKey.B,
        ["C"] = VirtualKey.C,
        ["D"] = VirtualKey.D,
        ["E"] = VirtualKey.E,
        ["F"] = VirtualKey.F,
        ["G"] = VirtualKey.G,
        ["H"] = VirtualKey.H,
        ["I"] = VirtualKey.I,
        ["J"] = VirtualKey.J,
        ["K"] = VirtualKey.K,
        ["L"] = VirtualKey.L,
        ["M"] = VirtualKey.M,
        ["N"] = VirtualKey.N,
        ["O"] = VirtualKey.O,
        ["P"] = VirtualKey.P,
        ["Q"] = VirtualKey.Q,
        ["R"] = VirtualKey.R,
        ["S"] = VirtualKey.S,
        ["T"] = VirtualKey.T,
        ["U"] = VirtualKey.U,
        ["V"] = VirtualKey.V,
        ["W"] = VirtualKey.W,
        ["X"] = VirtualKey.X,
        ["Y"] = VirtualKey.Y,
        ["Z"] = VirtualKey.Z,

        ["PAD0"] = VirtualKey.NumberPad0,
        ["PAD1"] = VirtualKey.NumberPad1,
        ["PAD2"] = VirtualKey.NumberPad2,
        ["PAD3"] = VirtualKey.NumberPad3,
        ["PAD4"] = VirtualKey.NumberPad4,
        ["PAD5"] = VirtualKey.NumberPad5,
        ["PAD6"] = VirtualKey.NumberPad6,
        ["PAD7"] = VirtualKey.NumberPad7,
        ["PAD8"] = VirtualKey.NumberPad8,
        ["PAD9"] = VirtualKey.NumberPad9,

        ["PAD+"] = VirtualKey.Add,
        ["PAD-"] = VirtualKey.Subtract,
        ["PAD*"] = VirtualKey.Multiply,
        ["PAD/"] = VirtualKey.Divide,
        ["PAD."] = VirtualKey.Decimal,

        ["F1"] = VirtualKey.F1,
        ["F2"] = VirtualKey.F2,
        ["F3"] = VirtualKey.F3,
        ["F4"] = VirtualKey.F4,
        ["F5"] = VirtualKey.F5,
        ["F6"] = VirtualKey.F6,
        ["F7"] = VirtualKey.F7,
        ["F8"] = VirtualKey.F8,
        ["F9"] = VirtualKey.F9,
        ["F10"] = VirtualKey.F10,
        ["F11"] = VirtualKey.F11,
        ["F12"] = VirtualKey.F12,

        ["`"] = (VirtualKey)192,
        ["-"] = (VirtualKey)189,
        ["="] = (VirtualKey)187,
        ["["] = (VirtualKey)219,
        ["]"] = (VirtualKey)221,
        ["\\"] = (VirtualKey)220,
        [";"] = (VirtualKey)186,
        ["'"] = (VirtualKey)222,
        [","] = (VirtualKey)188,
        ["."] = (VirtualKey)190,
        ["/"] = (VirtualKey)191,

        ["ESC"] = VirtualKey.Escape,
        ["ESCAPE"] = VirtualKey.Escape,
        ["SPACE"] = VirtualKey.Space,
        ["TAB"] = VirtualKey.Tab,
        ["ENTER"] = VirtualKey.Enter,
        ["BACKSPACE"] = VirtualKey.Back,
        ["BACK"] = VirtualKey.Back,
        ["CAPSLOCK"] = VirtualKey.CapitalLock,
        ["CAPITALLOCK"] = VirtualKey.CapitalLock,
        ["NUMLOCK"] = VirtualKey.NumberKeyLock,
        ["NUMLK"] = VirtualKey.NumberKeyLock,
        ["NUMBERKEYLOCK"] = VirtualKey.NumberKeyLock,
        ["SCROLL"] = VirtualKey.Scroll,
        ["SCROLLLOCK"] = VirtualKey.Scroll,
        ["PAUSE"] = VirtualKey.Pause,
        ["PRINT"] = VirtualKey.Print,
        ["PRTSC"] = VirtualKey.Print,
        ["PRINTSCREEN"] = VirtualKey.Print,
    };


    public static readonly Dictionary<VirtualKey, string> VirtualKeyToKeyName = new()
    {
        [VirtualKey.Shift] = "Shift",
        [VirtualKey.Control] = "Ctrl",
        [VirtualKey.Menu] = "Alt",
        [VirtualKey.LeftWindows] = "Win",
        [VirtualKey.RightWindows] = "Win",

        [VirtualKey.Insert] = "Insert",
        [VirtualKey.Delete] = "Delete",
        [VirtualKey.Home] = "Home",
        [VirtualKey.End] = "End",
        [VirtualKey.PageUp] = "PageUp",
        [VirtualKey.PageDown] = "PageDown",
        [VirtualKey.Left] = "←",
        [VirtualKey.Up] = "↑",
        [VirtualKey.Right] = "→",
        [VirtualKey.Down] = "↓",

        [VirtualKey.Number0] = "0",
        [VirtualKey.Number1] = "1",
        [VirtualKey.Number2] = "2",
        [VirtualKey.Number3] = "3",
        [VirtualKey.Number4] = "4",
        [VirtualKey.Number5] = "5",
        [VirtualKey.Number6] = "6",
        [VirtualKey.Number7] = "7",
        [VirtualKey.Number8] = "8",
        [VirtualKey.Number9] = "9",

        [VirtualKey.A] = "A",
        [VirtualKey.B] = "B",
        [VirtualKey.C] = "C",
        [VirtualKey.D] = "D",
        [VirtualKey.E] = "E",
        [VirtualKey.F] = "F",
        [VirtualKey.G] = "G",
        [VirtualKey.H] = "H",
        [VirtualKey.I] = "I",
        [VirtualKey.J] = "J",
        [VirtualKey.K] = "K",
        [VirtualKey.L] = "L",
        [VirtualKey.M] = "M",
        [VirtualKey.N] = "N",
        [VirtualKey.O] = "O",
        [VirtualKey.P] = "P",
        [VirtualKey.Q] = "Q",
        [VirtualKey.R] = "R",
        [VirtualKey.S] = "S",
        [VirtualKey.T] = "T",
        [VirtualKey.U] = "U",
        [VirtualKey.V] = "V",
        [VirtualKey.W] = "W",
        [VirtualKey.X] = "X",
        [VirtualKey.Y] = "Y",
        [VirtualKey.Z] = "Z",

        [VirtualKey.NumberPad0] = "Pad0",
        [VirtualKey.NumberPad1] = "Pad1",
        [VirtualKey.NumberPad2] = "Pad2",
        [VirtualKey.NumberPad3] = "Pad3",
        [VirtualKey.NumberPad4] = "Pad4",
        [VirtualKey.NumberPad5] = "Pad5",
        [VirtualKey.NumberPad6] = "Pad6",
        [VirtualKey.NumberPad7] = "Pad7",
        [VirtualKey.NumberPad8] = "Pad8",
        [VirtualKey.NumberPad9] = "Pad9",

        [VirtualKey.Add] = "Pad+",
        [VirtualKey.Subtract] = "Pad-",
        [VirtualKey.Multiply] = "Pad*",
        [VirtualKey.Divide] = "Pad/",
        [VirtualKey.Decimal] = "Pad.",

        [VirtualKey.F1] = "F1",
        [VirtualKey.F2] = "F2",
        [VirtualKey.F3] = "F3",
        [VirtualKey.F4] = "F4",
        [VirtualKey.F5] = "F5",
        [VirtualKey.F6] = "F6",
        [VirtualKey.F7] = "F7",
        [VirtualKey.F8] = "F8",
        [VirtualKey.F9] = "F9",
        [VirtualKey.F10] = "F10",
        [VirtualKey.F11] = "F11",
        [VirtualKey.F12] = "F12",

        [(VirtualKey)192] = "`",
        [(VirtualKey)189] = "-",
        [(VirtualKey)187] = "=",
        [(VirtualKey)219] = "[",
        [(VirtualKey)221] = "]",
        [(VirtualKey)220] = "\\",
        [(VirtualKey)186] = ";",
        [(VirtualKey)222] = "'",
        [(VirtualKey)188] = ",",
        [(VirtualKey)190] = ".",
        [(VirtualKey)191] = "/",

        [VirtualKey.Escape] = "Esc",
        [VirtualKey.Space] = "Space",
        [VirtualKey.Tab] = "Tab",
        [VirtualKey.Enter] = "Enter",
        [VirtualKey.Back] = "Backspace",
        [VirtualKey.CapitalLock] = "CapsLock",
        [VirtualKey.NumberKeyLock] = "NumberLock",
        [VirtualKey.Scroll] = "ScrollLock",
        [VirtualKey.Pause] = "Pause",
        [VirtualKey.Print] = "PrintScreen",
    };


    #endregion



    #region Device Callback


    private static int gamepadCount = 0;

    private static void GameInputDeviceCallback(LightGameInputCallbackToken callbackToken, object? context, LightIGameInputDevice device, ulong timestamp, GameInputDeviceStatus currentStatus, GameInputDeviceStatus previousStatus)
    {
        if (currentStatus.HasFlag(GameInputDeviceStatus.Connected))
        {
            GamepadConnected = true;
            if (previousStatus is GameInputDeviceStatus.NoStatus)
            {
                gamepadCount++;
            }
        }
        if (currentStatus is GameInputDeviceStatus.NoStatus)
        {
            gamepadCount--;
            if (gamepadCount == 0)
            {
                GamepadConnected = false;
            }
        }
    }


    #endregion



    #region System Button Callback


    private static void GameInputSystemButtonCallback(LightGameInputCallbackToken callbackToken, object? context, LightIGameInputDevice device, ulong timestamp, GameInputSystemButtons currentState, GameInputSystemButtons previousState)
    {
        if (!Enabled)
        {
            return;
        }
        try
        {
            bool currentGuide = currentState.HasFlag(GameInputSystemButtons.Guide);
            bool currentShare = currentState.HasFlag(GameInputSystemButtons.Share);
            bool previousGuide = previousState.HasFlag(GameInputSystemButtons.Guide);
            bool previousShare = previousState.HasFlag(GameInputSystemButtons.Share);
            if (currentGuide ^ previousGuide)
            {
                if (currentGuide)
                {
                    _guideGesture.Down(GetAction(GamepadButtonMapping.GuideDoublePress) is not GamepadButtonAction.None,
                                       EnableGamepadSimulateInput || GetAction(GamepadButtonMapping.GuideLongPress) is not GamepadButtonAction.None);
                }
                else
                {
                    _guideGesture.Up();
                }
            }
            if (currentShare ^ previousShare)
            {
                if (currentShare)
                {
                    RunAction(GamepadButtonMapping.SharePress);
                }
            }
        }
        catch { }
    }



    private static readonly ButtonGestureRecognizer _guideGesture = new(OnGuideGesture);


    private static void OnGuideGesture(ButtonGesture gesture)
    {
        if (gesture is ButtonGesture.LongPress && EnableGamepadSimulateInput)
        {
            GuideLongPress();
            return;
        }
        RunAction(gesture switch
        {
            ButtonGesture.DoublePress => GamepadButtonMapping.GuideDoublePress,
            ButtonGesture.LongPress => GamepadButtonMapping.GuideLongPress,
            _ => GamepadButtonMapping.GuidePress,
        });
    }


    /// <summary>执行手柄操作对应的动作。</summary>
    /// <param name="mapping">手柄操作。</param>
    private static void RunAction(GamepadButtonMapping mapping)
    {
        try
        {
            switch (GetAction(mapping))
            {
                case GamepadButtonAction.Screenshot:
                    _dispatcherQueue.TryEnqueue(ScreenCaptureService.Capture);
                    break;
                case GamepadButtonAction.ScreenRecord:
                    _dispatcherQueue.TryEnqueue(() => ScreenRecordService.Toggle(byGamepad: true));
                    break;
                case GamepadButtonAction.InstantReplay:
                    _dispatcherQueue.TryEnqueue(InstantReplayService.Save);
                    break;
                case GamepadButtonAction.PerformanceOverlay:
                    _dispatcherQueue.TryEnqueue(PerformanceOverlayService.Toggle);
                    break;
                case GamepadButtonAction.KeyboardKeys:
                    if (GetKeyMaps(mapping.KeysText, out _, out List<VirtualKeyCode> modifiers, out List<VirtualKeyCode> keys) && modifiers.Count + keys.Count > 0)
                    {
                        _inputSimulator.Keyboard.ModifiedKeyStroke(modifiers, keys);
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Run gamepad button action");
        }
    }


    private static void GuideLongPress()
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            MainWindow.Current.ShowByGamepad();
            if (_simulateInputTipsWindow?.AppWindow is null)
            {
                _simulateInputTipsWindow = new();
            }
            _simulateInputTipsWindow.Activate();
            _simulateInputEnabled = true;
        });
    }


    #endregion



    #region Input Loop


    private static void _inputLoopTimer_Elapsed(object? sender, System.Timers.ElapsedEventArgs e)
    {
        try
        {
            InputLoop();
        }
        catch { }
    }


    private static ulong _lastScrollTimestamp = 0;

    private static ulong _lastButtonsTimestamp = 0;

    private static GameInputGamepadButtons _lastGamepadButtons;

    private static bool _simulateInputEnabled = false;

    private static void InputLoop()
    {
        if (_gameInput is null)
        {
            return;
        }
        if (_gameInput.GetCurrentReading(GameInputKind.Gamepad, null, out LightIGameInputReading currentReading) is not 0)
        {
            return;
        }
        using (currentReading)
        {
            if (!currentReading.GetGamepadState(out GameInputGamepadState currentGamepadState))
            {
                return;
            }

            CheckGamepadThumbSticks(currentGamepadState.buttons);

            if (!_simulateInputEnabled)
            {
                return;
            }

            ulong currentTimestamp = _gameInput.GetCurrentTimestamp();
            ulong currentRreadingTimestamp = currentReading.GetTimestamp();

            MouseMove(currentGamepadState);
            SwitchWindow(currentGamepadState, currentTimestamp);
            if (currentTimestamp - _lastScrollTimestamp > 100_000)
            {
                MouseScroll(currentGamepadState);
                _lastScrollTimestamp = currentTimestamp;
            }
            if (currentRreadingTimestamp - _lastButtonsTimestamp > 0)
            {
                ButtonClick(currentGamepadState);
                _lastButtonsTimestamp = currentRreadingTimestamp;
            }
        }
    }



    private static GameInputGamepadButtons _lastThumbSticks;


    private static void CheckGamepadThumbSticks(GameInputGamepadButtons gamepadButtons)
    {
        const GameInputGamepadButtons ThumbSticks = GameInputGamepadButtons.LeftThumbstick | GameInputGamepadButtons.RightThumbstick;
        GameInputGamepadButtons currentThumbSticks = gamepadButtons & ThumbSticks;
        bool thumbSticksChanged = currentThumbSticks != _lastThumbSticks;
        if (thumbSticksChanged && currentThumbSticks == ThumbSticks)
        {
            _simulateInputEnabled = !_simulateInputEnabled;
            if (_simulateInputEnabled)
            {
                ShowSimulateInputTipsWindow();
            }
            else
            {
                HideSimulateInputTipsWindow();
            }
        }
        _lastThumbSticks = currentThumbSticks;
    }



    private static int mouseMoveRepeatCount = 0;


    private static void MouseMove(GameInputGamepadState state)
    {
        mouseMoveRepeatCount++;

        float x = state.leftThumbstickX;
        float y = state.leftThumbstickY;

        float deadZone = 0.1f;
        float speedFactor = 10;
        float exponent = 1.5f;

        float magnitude = MathF.Sqrt(x * x + y * y);
        if (magnitude >= deadZone)
        {
            float exp = MathF.Pow(magnitude, exponent);
            float gain = 1f + MathF.Min(mouseMoveRepeatCount, 250) / 125;
            int dx = (int)(x * speedFactor * exp * gain);
            int dy = (int)(-y * speedFactor * exp * gain);
            _inputSimulator.Mouse.MoveMouseBy(dx, dy);
        }
        else
        {
            mouseMoveRepeatCount = 0;
        }
    }


    private static void MouseScroll(GameInputGamepadState state)
    {
        float x = state.rightThumbstickX;
        float y = state.rightThumbstickY;

        float magnitude = MathF.Sqrt(x * x + y * y);
        if (magnitude < 0.2f)
        {
            return;
        }
        int dx = MathF.Abs(x) < 0.2f ? 0 : (int)(x * MathF.Pow(magnitude, 1.5f) * 10);
        int dy = MathF.Abs(y) < 0.2f ? 0 : (int)(y * MathF.Pow(magnitude, 1.5f) * 10);
        _inputSimulator.Mouse.HorizontalScroll(dx).VerticalScroll(dy);
    }


    private static void ButtonClick(GameInputGamepadState state)
    {
        GameInputGamepadButtons changedButtons = state.buttons ^ _lastGamepadButtons;
        _lastGamepadButtons = state.buttons;

        if (changedButtons.HasFlag(GameInputGamepadButtons.A))
        {
            if (state.buttons.HasFlag(GameInputGamepadButtons.A))
            {
                _inputSimulator.Mouse.LeftButtonDown();
            }
            else
            {
                _inputSimulator.Mouse.LeftButtonUp();
            }
        }
        if (changedButtons.HasFlag(GameInputGamepadButtons.B))
        {
            if (state.buttons.HasFlag(GameInputGamepadButtons.B))
            {
                _inputSimulator.Mouse.RightButtonDown();
            }
            else
            {
                _inputSimulator.Mouse.RightButtonUp();
            }
        }
        KeyEvent(changedButtons, state.buttons, GameInputGamepadButtons.X, VirtualKeyCode.RETURN);
        KeyEvent(changedButtons, state.buttons, GameInputGamepadButtons.Y, VirtualKeyCode.ESCAPE);
        KeyEvent(changedButtons, state.buttons, GameInputGamepadButtons.DPadLeft, VirtualKeyCode.LEFT);
        KeyEvent(changedButtons, state.buttons, GameInputGamepadButtons.DPadUp, VirtualKeyCode.UP);
        KeyEvent(changedButtons, state.buttons, GameInputGamepadButtons.DPadRight, VirtualKeyCode.RIGHT);
        KeyEvent(changedButtons, state.buttons, GameInputGamepadButtons.DPadDown, VirtualKeyCode.DOWN);
    }


    private static void KeyEvent(GameInputGamepadButtons changedButtons, GameInputGamepadButtons currentButtons, GameInputGamepadButtons keyButton, VirtualKeyCode vk)
    {
        if (changedButtons.HasFlag(keyButton))
        {
            if (currentButtons.HasFlag(keyButton))
            {
                _inputSimulator.Keyboard.KeyDown(vk);
            }
            else
            {
                _inputSimulator.Keyboard.KeyUp(vk);
            }
        }
    }



    private static ulong _lastSwitchWindowTimestamp = 0;

    private static GameInputGamepadButtons _lastShoulderButtons;

    private static void SwitchWindow(GameInputGamepadState state, ulong currentTimestamp)
    {
        const GameInputGamepadButtons ShoulderButtons = GameInputGamepadButtons.LeftShoulder | GameInputGamepadButtons.RightShoulder;
        GameInputGamepadButtons currentShoulderButtons = state.buttons & ShoulderButtons;
        GameInputGamepadButtons changedShoulderButtons = _lastShoulderButtons ^ currentShoulderButtons;
        if (changedShoulderButtons > 0 && currentShoulderButtons == 0)
        {
            // 松开所有肩键
            _inputSimulator.Keyboard.KeyUp(VirtualKeyCode.MENU);
        }
        else if (changedShoulderButtons.HasFlag(GameInputGamepadButtons.LeftShoulder) && currentShoulderButtons.HasFlag(GameInputGamepadButtons.LeftShoulder))
        {
            // 按下左肩键
            _inputSimulator.Keyboard.KeyDown(VirtualKeyCode.MENU);
            _inputSimulator.Keyboard.KeyDown(VirtualKeyCode.SHIFT, VirtualKeyCode.TAB);
            _inputSimulator.Keyboard.KeyUp(VirtualKeyCode.SHIFT, VirtualKeyCode.TAB);
            _lastSwitchWindowTimestamp = currentTimestamp;
        }
        else if (changedShoulderButtons.HasFlag(GameInputGamepadButtons.RightShoulder) && currentShoulderButtons.HasFlag(GameInputGamepadButtons.RightShoulder))
        {
            // 按下右肩键
            _inputSimulator.Keyboard.KeyDown(VirtualKeyCode.MENU);
            _inputSimulator.Keyboard.KeyDown(VirtualKeyCode.TAB);
            _inputSimulator.Keyboard.KeyUp(VirtualKeyCode.TAB);
            _lastSwitchWindowTimestamp = currentTimestamp;
        }
        else if (changedShoulderButtons.HasFlag(GameInputGamepadButtons.LeftShoulder) && !currentShoulderButtons.HasFlag(GameInputGamepadButtons.LeftShoulder))
        {
            // 松开左肩键
            _lastSwitchWindowTimestamp = currentTimestamp;
        }
        else if (changedShoulderButtons.HasFlag(GameInputGamepadButtons.RightShoulder) && !currentShoulderButtons.HasFlag(GameInputGamepadButtons.RightShoulder))
        {
            // 松开右肩键
            _lastSwitchWindowTimestamp = currentTimestamp;
        }
        else if (currentShoulderButtons > 0 && currentTimestamp - _lastSwitchWindowTimestamp > 400_000)
        {
            // 长按肩键
            if (currentShoulderButtons is GameInputGamepadButtons.LeftShoulder)
            {
                _inputSimulator.Keyboard.KeyDown(VirtualKeyCode.SHIFT, VirtualKeyCode.TAB);
                _inputSimulator.Keyboard.KeyUp(VirtualKeyCode.SHIFT, VirtualKeyCode.TAB);
            }
            if (currentShoulderButtons is GameInputGamepadButtons.RightShoulder)
            {
                _inputSimulator.Keyboard.KeyDown(VirtualKeyCode.TAB);
                _inputSimulator.Keyboard.KeyUp(VirtualKeyCode.TAB);
            }
            _lastSwitchWindowTimestamp = currentTimestamp;
        }
        _lastShoulderButtons = currentShoulderButtons;
    }


    #endregion



    #region Xbox Game Bar


    /// <summary>需要接管导航键、不让它打开 Xbox Game Bar 的时机。</summary>
    private enum GuideButtonTakeover
    {
        None,
        WhileGameRunning,
        Always,
    }


    /// <summary>根据导航键各操作的动作决定何时接管：键盘按键在任何时候都有用，其他动作只对正在运行的游戏有用。</summary>
    private static GuideButtonTakeover GetGuideButtonTakeover()
    {
        GamepadButtonAction[] actions = [GetAction(GamepadButtonMapping.GuidePress), GetAction(GamepadButtonMapping.GuideDoublePress), GetAction(GamepadButtonMapping.GuideLongPress)];
        if (actions.Contains(GamepadButtonAction.KeyboardKeys))
        {
            return GuideButtonTakeover.Always;
        }
        return actions.Any(x => x is not GamepadButtonAction.None) ? GuideButtonTakeover.WhileGameRunning : GuideButtonTakeover.None;
    }


    /// <summary>修改导航键的动作后调用，按最新设置接管或还原导航键。</summary>
    public static void UpdateGuideButtonTakeover()
    {
        if (!Enabled || !Initialized)
        {
            return;
        }
        GuideButtonTakeover takeover = GetGuideButtonTakeover();
        if (takeover is GuideButtonTakeover.Always || (takeover is GuideButtonTakeover.WhileGameRunning && RunningGameService.GetRunningGameCount() > 0))
        {
            DisableGamepadGuideButtonForGameBar();
        }
        else
        {
            RestoreGamepadGuideButtonForGameBar();
        }
    }


    public static void DisableGamepadGuideButtonForGameBar()
    {
        try
        {
            Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0, RegistryValueKind.DWord);
            // 记下「这个 0 是我们写的」，退出与下次启动据此判断该不该还原，避免覆盖用户自己关掉的引导键
            AppConfig.GamepadGuideButtonTakenOver = true;
        }
        catch { }
    }


    public static void RestoreGamepadGuideButtonForGameBar()
    {
        try
        {
            Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 1, RegistryValueKind.DWord);
            AppConfig.GamepadGuideButtonTakenOver = false;
        }
        catch { }
    }


    /// <summary>
    /// 退出应用或关闭手柄增强时还原引导键：仅当接管标记还在时才还原。
    /// 无条件还原会把用户自己在 GameBar 里关掉的引导键又打开。
    /// </summary>
    public static void RestoreGamepadGuideButtonOnExit()
    {
        if (AppConfig.GamepadGuideButtonTakenOver)
        {
            RestoreGamepadGuideButtonForGameBar();
        }
    }


    /// <summary>
    /// 启动时自愈：上次进程被强杀或崩溃会让接管标记与 <c>UseNexusForGameBarEnabled=0</c> 一起残留，
    /// 用户会发现引导键再也按不出 GameBar。当前配置并非「总是接管」时把它还原
    /// —— 「游戏运行时接管」模式此刻尚无游戏在跑，同样应处于还原状态，真正需要接管时
    /// <see cref="Initialize"/> 与 <see cref="DisableGamepadGuideButtonForGameBarBecauseOfGameStart"/> 会再关掉。
    /// </summary>
    public static void RestoreGamepadGuideButtonIfNotAlwaysTakenOver()
    {
        if (!AppConfig.GamepadGuideButtonTakenOver)
        {
            return;
        }
        if (AppConfig.EnableGamepadController && GetGuideButtonTakeover() is GuideButtonTakeover.Always)
        {
            return;
        }
        RestoreGamepadGuideButtonForGameBar();
    }


    public static void DisableGamepadGuideButtonForGameBarBecauseOfGameStart()
    {
        if (Enabled && Initialized && GetGuideButtonTakeover() is GuideButtonTakeover.WhileGameRunning && RunningGameService.GetRunningGameCount() > 0)
        {
            DisableGamepadGuideButtonForGameBar();
        }
    }


    public static void RestoreGamepadGuideButtonForGameBarBecauseOfGameExit()
    {
        if (Enabled && Initialized && GetGuideButtonTakeover() is GuideButtonTakeover.WhileGameRunning && RunningGameService.GetRunningGameCount() == 0)
        {
            RestoreGamepadGuideButtonForGameBar();
        }
    }


    public static void EnableXboxGameBarCapture()
    {
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1, RegistryValueKind.DWord);
    }


    public static void DisbaleXboxGameBarCapture()
    {
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, RegistryValueKind.DWord);
    }


    #endregion



    #region Simulate Input Window



    private static SimulateInputTipsWindow? _simulateInputTipsWindow;



    private static void ShowSimulateInputTipsWindow()
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_simulateInputTipsWindow?.AppWindow is null)
            {
                _simulateInputTipsWindow = new();
            }
            _simulateInputTipsWindow.Activate();
        });
    }


    private static void HideSimulateInputTipsWindow()
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            _simulateInputTipsWindow?.Hide();
        });
    }



    #endregion


}
