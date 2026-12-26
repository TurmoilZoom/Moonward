using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 选择使用哪个网络。默认「自动」，拔插网线、连接 Wi-Fi 后列表跟着更新。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class LanTransferNetworkPicker : UserControl
{

    private readonly ILogger<LanTransferNetworkPicker> _logger = AppConfig.GetLogger<LanTransferNetworkPicker>();

    /// <summary>接上一个网络时系统会连续通知好几次，等停下来再查询。</summary>
    private readonly DispatcherQueueTimer _reloadTimer;

    private bool _loaded;

    private bool _closed;

    private bool _initialized;


    public LanTransferNetworkPicker()
    {
        this.InitializeComponent();
        UpdateItems();
        _reloadTimer = DispatcherQueue.CreateTimer();
        _reloadTimer.Interval = TimeSpan.FromMilliseconds(500);
        _reloadTimer.IsRepeating = false;
        _reloadTimer.Tick += (_, _) => _ = ReloadAsync();
        Loaded += LanTransferNetworkPicker_Loaded;
    }


    /// <summary>用户改选了另一个网络。</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>本机的网络有变化。</summary>
    public event EventHandler? NetworksChanged;


    public bool CanChange { get; set => SetProperty(ref field, value); } = true;

    /// <summary>用户选择的网络，<see langword="null"/> 时为自动。</summary>
    internal LanTransferNetwork? SelectedNetwork { get; private set; }

    /// <summary>用户选择的网络当前可用，选择自动时总是可用。</summary>
    internal bool IsSelectedNetworkConnected => SelectedNetwork is null || SelectedNetwork.FindIn(Networks) is not null;

    /// <summary>本机当前可用的网络，优先的在前。</summary>
    internal List<LanTransferNetwork> Networks { get; private set; } = [];


    /// <summary>
    /// 窗口关闭时停止监听网络变化。
    /// </summary>
    public void Close()
    {
        _closed = true;
        NetworkChange.NetworkAddressChanged -= NetworkChange_NetworkAddressChanged;
        _reloadTimer.Stop();
    }


    private void LanTransferNetworkPicker_Loaded(object sender, RoutedEventArgs e)
    {
        // Loaded 可能不止一次触发
        if (!_loaded && !_closed)
        {
            _loaded = true;
            NetworkChange.NetworkAddressChanged += NetworkChange_NetworkAddressChanged;
            _ = ReloadAsync();
        }
    }


    private void NetworkChange_NetworkAddressChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed)
            {
                _reloadTimer.Start();
            }
        });
    }


    /// <summary>
    /// 重新查询本机的网络。
    /// </summary>
    internal async Task ReloadAsync()
    {
        try
        {
            List<LanTransferNetwork> networks = await Task.Run(LanTransferNetwork.GetAll);
            if (_closed)
            {
                return;
            }
            // 第一次查询只是填充列表，不算变化
            bool initialized = _initialized;
            _initialized = true;
            if (!networks.Select(GetKey).SequenceEqual(Networks.Select(GetKey)))
            {
                Networks = networks;
                UpdateItems();
                if (initialized)
                {
                    NetworksChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Get local networks");
        }
    }


    private static (string, string, string, long) GetKey(LanTransferNetwork network) => (network.Id, network.Name, network.Address.ToString(), network.Speed);


    /// <summary>
    /// 更新列表并保留用户的选择。选中的网络断开后仍留在列表里，不悄悄换成别的。
    /// </summary>
    private void UpdateItems()
    {
        LanTransferNetwork? current = SelectedNetwork?.FindIn(Networks);
        List<LanTransferNetworkItem> items = [new LanTransferNetworkItem(null, true), .. Networks.Select(x => new LanTransferNetworkItem(x, true))];
        if (SelectedNetwork is not null && current is null)
        {
            items.Add(new LanTransferNetworkItem(SelectedNetwork, false));
        }
        SelectedNetwork = current ?? SelectedNetwork;
        ComboBox_Network.ItemsSource = items;
        ComboBox_Network.SelectedItem = items.First(x => x.Network == SelectedNetwork);
    }


    private void ComboBox_Network_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 更换列表时选中项会短暂清空，换完仍是原来的网络，都不算改选
        if (ComboBox_Network.SelectedItem is LanTransferNetworkItem item && item.Network != SelectedNetwork)
        {
            SelectedNetwork = item.Network;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

}
