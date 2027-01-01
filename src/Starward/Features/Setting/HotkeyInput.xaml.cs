using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using Windows.System;
using Windows.UI.Core;


namespace Starward.Features.Setting;

/// <summary>
/// 一组快捷键：平时用键帽显示，点开小窗才能改键、恢复默认或清除。改键期间小窗里的录入区独占键盘输入。
/// </summary>
public sealed partial class HotkeyInput : UserControl
{


    public HotkeyInput()
    {
        InitializeComponent();
        UpdateKeys();
        this.Unloaded += HotkeyInput_Unloaded;
    }



    public int HotkeyId { get; set; }


    public VirtualKeyModifiers Modifiers { get; private set; }


    public VirtualKey Key { get; private set; }


    /// <summary>显示状态，决定末尾的图标；<see cref="HoykeyInputState.Edit"/> 表示小窗开着、还没得到结果。</summary>
    public HoykeyInputState State
    {
        get; set
        {
            field = value;
            FontIcon_Edit.Visibility = value is HoykeyInputState.None or HoykeyInputState.Edit ? Visibility.Visible : Visibility.Collapsed;
            FontIcon_Success.Visibility = value is HoykeyInputState.Success ? Visibility.Visible : Visibility.Collapsed;
            FontIcon_Warning.Visibility = value is HoykeyInputState.Warning ? Visibility.Visible : Visibility.Collapsed;
        }
    }


    /// <summary>是否把按键调暗，表示这个快捷键没有启用。仍然可以改键。</summary>
    public bool IsDimmed
    {
        get; set
        {
            field = value;
            ItemsControl_Keys.Opacity = value ? 0.4 : 1;
        }
    }


    public event EventHandler<HotkeyInputEventArg> HotkeyEditing;

    public event EventHandler<HotkeyEditFinishedEventArg> HotkeyEditFinished;

    public event EventHandler<HotkeyInputEventArg> HotkeyDeleted;


    public bool SetHotkey(VirtualKeyModifiers modifiers, VirtualKey key)
    {
        if (IsHotkeyAvaliable(modifiers, key))
        {
            Modifiers = modifiers;
            Key = key;
            UpdateKeys();
            State = HoykeyInputState.None;
            return true;
        }
        else
        {
            return false;
        }
    }


    public bool SetHotkey(uint fsModifiers, uint key)
    {
        return SetHotkey(ToVirtualKeyModifiers(fsModifiers), (VirtualKey)key);
    }


    /// <summary>
    /// 小窗打开：暂时注销当前快捷键（否则按下同一组按键会直接触发功能），开始录入。
    /// </summary>
    private void Flyout_Edit_Opened(object? sender, object e)
    {
        ResetEditing();
        State = HoykeyInputState.Edit;
        OnHotkeyEditing();
        Button_RestoreDefault.IsEnabled = HotkeyManager.GetHotkeyInfo(HotkeyId) is HotkeyManager.HotkeyInfo info
            && (Modifiers != ToVirtualKeyModifiers((uint)info.DefaultModifiers) || Key != (VirtualKey)info.DefaultKey);
        Button_DeleteHotkey.IsEnabled = IsHotkeyAvaliable(Modifiers, Key);
        UpdateEditingKeys();
        ContentControl_Recorder.Focus(FocusState.Programmatic);
    }


    /// <summary>
    /// 小窗关闭。没有得到结果（按 Esc、点了别处、切到其他程序）就算取消，按键恢复原样。
    /// </summary>
    private void Flyout_Edit_Closed(object? sender, object e)
    {
        CancelEditing();
    }


    private void CancelEditing()
    {
        ResetEditing();
        if (State is HoykeyInputState.Edit)
        {
            OnHotkeyEditFinished();
        }
    }


    private void ResetEditing()
    {
        _pressedKeys.Clear();
        _editingModifiers = VirtualKeyModifiers.None;
        _editingKey = VirtualKey.None;
    }


    private void ContentControl_Recorder_GotFocus(object sender, RoutedEventArgs e)
    {
        Border_Recording.Visibility = Visibility.Visible;
    }


    private void ContentControl_Recorder_LostFocus(object sender, RoutedEventArgs e)
    {
        // 收不到松开按键的事件了，按到一半的不算
        Border_Recording.Visibility = Visibility.Collapsed;
        ResetEditing();
        UpdateEditingKeys();
    }


    private void ContentControl_Recorder_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        ContentControl_Recorder.Focus(FocusState.Pointer);
        e.Handled = true;
    }


    private void ContentControl_Recorder_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        try
        {
            if (e.Key is VirtualKey.Escape or VirtualKey.Tab)
            {
                // 留给小窗自己处理：关闭、移动焦点
                return;
            }
            // 方向键、翻页键等会被小窗用来滚动
            e.Handled = true;
            if (e.KeyStatus.WasKeyDown)
            {
                return;
            }
            if (!_pressedKeys.Contains(e.Key))
            {
                _pressedKeys.Add(e.Key);
            }
            _editingModifiers = GetKeyModifiers();
            _editingKey = !IsModifierKey(e.Key) && AvaliableKeyDict.ContainsKey(e.Key) ? e.Key : VirtualKey.None;
            UpdateEditingKeys();
        }
        catch { }
    }


    private void ContentControl_Recorder_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        try
        {
            _pressedKeys.Remove(e.Key);
            if (IsHotkeyAvaliable(_editingModifiers, _editingKey))
            {
                // 全部松开才算按完
                if (_pressedKeys.Count == 0)
                {
                    OnHotkeyEditFinished();
                }
                return;
            }

            if (IsModifierKey(e.Key))
            {
                _editingModifiers &= e.Key switch
                {
                    VirtualKey.Control => ~VirtualKeyModifiers.Control,
                    VirtualKey.Shift => ~VirtualKeyModifiers.Shift,
                    VirtualKey.Menu => ~VirtualKeyModifiers.Menu,
                    _ => ~VirtualKeyModifiers.Windows,
                };
            }
            else if (e.Key == _editingKey)
            {
                _editingKey = VirtualKey.None;
            }
            UpdateEditingKeys();
        }
        catch { }
    }


    private void Button_RestoreDefault_Click(object sender, RoutedEventArgs e)
    {
        if (HotkeyManager.GetHotkeyInfo(HotkeyId) is HotkeyManager.HotkeyInfo info)
        {
            _editingModifiers = ToVirtualKeyModifiers((uint)info.DefaultModifiers);
            _editingKey = (VirtualKey)info.DefaultKey;
            OnHotkeyEditFinished();
        }
    }


    private void Button_DeleteHotkey_Click(object sender, RoutedEventArgs e)
    {
        Modifiers = VirtualKeyModifiers.None;
        Key = VirtualKey.None;
        UpdateKeys();
        // 先离开编辑状态，小窗关闭时才不会当成取消
        State = HoykeyInputState.None;
        Flyout_Edit.Hide();
        HotkeyDeleted?.Invoke(this, new HotkeyInputEventArg
        {
            HotkeyId = HotkeyId,
            Modifiers = 0,
            Key = 0,
            fsModifiers = 0,
        });
    }


    private void HotkeyInput_Unloaded(object sender, RoutedEventArgs e)
    {
        this.Unloaded -= HotkeyInput_Unloaded;
        // 小窗开着时离开页面：要把打开时注销的快捷键注册回去
        CancelEditing();
        Flyout_Edit.Hide();
        Flyout_Edit.Opened -= Flyout_Edit_Opened;
        Flyout_Edit.Closed -= Flyout_Edit_Closed;
        ContentControl_Recorder.GotFocus -= ContentControl_Recorder_GotFocus;
        ContentControl_Recorder.LostFocus -= ContentControl_Recorder_LostFocus;
        ContentControl_Recorder.PointerPressed -= ContentControl_Recorder_PointerPressed;
        ContentControl_Recorder.KeyDown -= ContentControl_Recorder_KeyDown;
        ContentControl_Recorder.KeyUp -= ContentControl_Recorder_KeyUp;
        Button_RestoreDefault.Click -= Button_RestoreDefault_Click;
        Button_DeleteHotkey.Click -= Button_DeleteHotkey_Click;
    }



    private List<VirtualKey> _pressedKeys = new();

    private VirtualKeyModifiers _editingModifiers;

    private VirtualKey _editingKey;


    /// <summary>刷新平时显示的键帽，没有设置按键时改为提示点击设置。</summary>
    private void UpdateKeys()
    {
        string[] keys = GetKeyNames(Modifiers, Key);
        ItemsControl_Keys.ItemsSource = keys;
        ItemsControl_Keys.Visibility = keys.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextBlock_ClickToSetHotkey.Visibility = keys.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(Button_EditHotkey, GetHotkeyText(Modifiers, Key) ?? Lang.HotkeyInput_ClickToSetShortcutKeys);
    }


    /// <summary>刷新录入区的键帽：正在按的按键；还没按时调暗显示当前按键。</summary>
    private void UpdateEditingKeys()
    {
        string[] keys = GetKeyNames(_editingModifiers, _editingKey);
        ItemsControl_EditingKeys.Opacity = keys.Length > 0 ? 1 : 0.4;
        ItemsControl_EditingKeys.ItemsSource = keys.Length > 0 ? keys : GetKeyNames(Modifiers, Key);
    }


    /// <summary>
    /// 一组按键逐个的显示名称，如 <c>["Ctrl", "Alt", "D"]</c>。
    /// </summary>
    /// <param name="modifiers">修饰键。</param>
    /// <param name="key">主键，不在 <see cref="AvaliableKeyDict"/> 里的忽略。</param>
    /// <returns>按键名称，没有任何按键时为空数组。</returns>
    private static string[] GetKeyNames(VirtualKeyModifiers modifiers, VirtualKey key)
    {
        List<string> names = [];
        if (modifiers.HasFlag(VirtualKeyModifiers.Windows))
        {
            names.Add("Win");
        }
        if (modifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            names.Add("Ctrl");
        }
        if (modifiers.HasFlag(VirtualKeyModifiers.Menu))
        {
            names.Add("Alt");
        }
        if (modifiers.HasFlag(VirtualKeyModifiers.Shift))
        {
            names.Add("Shift");
        }
        if (AvaliableKeyDict.TryGetValue(key, out string? name))
        {
            names.Add(name);
        }
        return [.. names];
    }


    private static string? GetHotkeyText(VirtualKeyModifiers modifiers, VirtualKey key)
    {
        string[] names = GetKeyNames(modifiers, key);
        return names.Length > 0 ? string.Join(" + ", names) : null;
    }


    public static string? GetHotkeyText(uint fsModifiers, uint key)
    {
        return GetHotkeyText(ToVirtualKeyModifiers(fsModifiers), (VirtualKey)key);
    }


    private static bool IsHotkeyAvaliable(VirtualKeyModifiers modifiers, VirtualKey key)
    {
        if (modifiers == 0 && key >= VirtualKey.F1 && key <= VirtualKey.F12)
        {
            return true;
        }
        else if ((modifiers.HasFlag(VirtualKeyModifiers.Control)
                  || modifiers.HasFlag(VirtualKeyModifiers.Menu)
                  || modifiers.HasFlag(VirtualKeyModifiers.Shift)
                  || modifiers.HasFlag(VirtualKeyModifiers.Windows))
                  && AvaliableKeyDict.ContainsKey(key))
        {
            return true;
        }
        return false;
    }


    public static bool IsHotkeyAvaliable(uint fsModifiers, uint key)
    {
        return IsHotkeyAvaliable(ToVirtualKeyModifiers(fsModifiers), (VirtualKey)key);
    }


    private static bool IsModifierKey(VirtualKey key)
    {
        return key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu or VirtualKey.LeftWindows or VirtualKey.RightWindows;
    }


    private static VirtualKeyModifiers GetKeyModifiers()
    {
        VirtualKeyModifiers modifiers = 0;
        if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down))
        {
            modifiers |= VirtualKeyModifiers.Control;
        }
        if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down))
        {
            modifiers |= VirtualKeyModifiers.Shift;
        }
        if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down))
        {
            modifiers |= VirtualKeyModifiers.Menu;
        }
        if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.LeftWindows).HasFlag(CoreVirtualKeyStates.Down)
            || InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.RightWindows).HasFlag(CoreVirtualKeyStates.Down))
        {
            modifiers |= VirtualKeyModifiers.Windows;
        }
        return modifiers;
    }


    private void OnHotkeyEditing()
    {
        HotkeyEditing?.Invoke(this, new HotkeyInputEventArg
        {
            HotkeyId = HotkeyId,
            Modifiers = Modifiers,
            Key = Key,
            fsModifiers = SwitchModifiesBit01((uint)Modifiers),
        });
    }


    /// <summary>
    /// 结束改键并关闭小窗：录到了可用的按键就改成它，否则保持原样。
    /// </summary>
    private void OnHotkeyEditFinished()
    {
        bool avaliable = IsHotkeyAvaliable(_editingModifiers, _editingKey);
        bool changed = avaliable && (Modifiers != _editingModifiers || Key != _editingKey);
        if (avaliable)
        {
            Modifiers = _editingModifiers;
            Key = _editingKey;
        }
        UpdateKeys();
        // 先离开编辑状态，小窗关闭时才不会再结束一次
        State = HoykeyInputState.None;
        Flyout_Edit.Hide();
        HotkeyEditFinished?.Invoke(this, new HotkeyEditFinishedEventArg
        {
            HotkeyId = HotkeyId,
            Modifiers = Modifiers,
            Key = Key,
            fsModifiers = SwitchModifiesBit01((uint)Modifiers),
            HotkeyAvaliable = IsHotkeyAvaliable(Modifiers, Key),
            HotkeyChanged = changed,
        });
    }


    /// <summary>把 <c>RegisterHotKey</c> 的修饰键转成 <see cref="VirtualKeyModifiers"/>。</summary>
    private static VirtualKeyModifiers ToVirtualKeyModifiers(uint fsModifiers)
    {
        return (VirtualKeyModifiers)SwitchModifiesBit01(fsModifiers);
    }


    private static uint SwitchModifiesBit01(uint modifiers)
    {
        uint bit0 = (modifiers & 0b01);
        uint bit1 = (modifiers & 0b10);
        uint mod = (uint)(modifiers & ~0b11);
        return mod | (bit0 << 1) | (bit1 >> 1);
    }


    public static readonly Dictionary<VirtualKey, string> AvaliableKeyDict = new()
    {
        [VirtualKey.Shift] = "Shift",
        [VirtualKey.Control] = "Ctrl",
        [VirtualKey.Menu] = "Alt",
        [VirtualKey.LeftWindows] = "Win",
        [VirtualKey.RightWindows] = "Win",

        [VirtualKey.PageUp] = "PageUp",
        [VirtualKey.PageDown] = "PageDown",
        [VirtualKey.End] = "End",
        [VirtualKey.Home] = "Home",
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
    };

}



public enum HoykeyInputState
{
    None = 0,
    Edit = 1,
    Success = 2,
    Warning = 3,
}


public class HotkeyInputEventArg : EventArgs
{
    public required int HotkeyId { get; init; }

    public required VirtualKeyModifiers Modifiers { get; init; }

    public required VirtualKey Key { get; init; }

    public required uint fsModifiers { get; init; }
}



public class HotkeyEditFinishedEventArg : HotkeyInputEventArg
{
    public required bool HotkeyAvaliable { get; set; }

    public required bool HotkeyChanged { get; set; }
}
