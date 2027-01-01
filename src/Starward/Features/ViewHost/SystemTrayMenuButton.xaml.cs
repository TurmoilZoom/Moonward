using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;


namespace Starward.Features.ViewHost;

/// <summary>
/// 系统托盘菜单里的一行：图标、名称，行尾可带快捷键。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class SystemTrayMenuButton : Button
{


    public SystemTrayMenuButton()
    {
        this.InitializeComponent();
    }


    /// <summary>图标字符。</summary>
    public string Glyph { get; set => SetProperty(ref field, value); } = "";


    /// <summary>名称。</summary>
    public string Text { get; set => SetProperty(ref field, value); } = "";


    /// <summary>行尾显示的快捷键，为 null 时不显示。</summary>
    public string? HotkeyText { get; set => SetProperty(ref field, value); }


    /// <summary>是否正在执行，执行期间图标换成转圈。</summary>
    public bool IsBusy { get; set => SetProperty(ref field, value); }


}
