using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;

namespace Starward.Features.GameRecord;

/// <summary>
/// 工具箱各数据页右上角「分享」右侧的刷新图标按钮，执行期间显示转圈。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class GameRecordRefreshButton : UserControl
{

    public GameRecordRefreshButton()
    {
        InitializeComponent();
    }


    /// <summary>所在页面的刷新命令。</summary>
    public IAsyncRelayCommand? Command { get; set => SetProperty(ref field, value); }

}
