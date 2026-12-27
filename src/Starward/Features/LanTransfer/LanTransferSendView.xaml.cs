using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.Notification;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 局域网传输的发送页：选择要发送的游戏，或文件和文件夹，共享给知道验证码的设备。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class LanTransferSendView : UserControl
{

    /// <summary>虚拟机、VPN 等网卡多时地址也多，显示太多反而不知道该用哪个，只列优先的几个。</summary>
    private const int MaxDisplayAddresses = 4;

    /// <summary>防火墙会拦截时，每隔多久（毫秒）再检查一次。</summary>
    private const long FirewallCheckInterval = 4000;

    /// <summary>工具箱和游戏下载的两个窗口共用，限制的是本机发送的总速度。</summary>
    private static readonly LanTransferSpeedLimiter _speedLimiter = new() { BytesPerSecond = (long)AppConfig.LanTransferSpeedLimit << 20 };

    private static event Action? SpeedLimitChanged;

    private static event Action? RequireCodeChanged;

    private readonly ILogger<LanTransferSendView> _logger = AppConfig.GetLogger<LanTransferSendView>();

    private readonly DispatcherQueueTimer _timer;

    /// <summary>关闭窗口时取消还没统计完的大小。</summary>
    private readonly CancellationTokenSource _cts = new();

    private LanTransferServer? _server;

    /// <summary>用户指定的、正在共享的网络，<see langword="null"/> 时在全部网络上共享。</summary>
    private LanTransferNetwork? _sharedNetwork;

    private bool _isNetworkLost;

    /// <summary>防火墙会不会拦截，还没有检查完或查不到时为 <see langword="null"/>。</summary>
    private LanTransferFirewallResult? _firewall;

    /// <summary>已经检查过防火墙，在这之前不急着显示提示。</summary>
    private bool _firewallChecked;

    private bool _isCheckingFirewall;

    private long _lastFirewallCheck;

    private bool _loaded;

    private bool _closed;


    public LanTransferSendView()
    {
        this.InitializeComponent();
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => RefreshState();
        Loaded += LanTransferSendView_Loaded;
    }


    /// <summary>设备收完或中断，用户没在看窗口时用系统通知告知。</summary>
    internal event Action<SystemNotification>? NotificationRequested;

    /// <summary>传输的用途，要在加载前设置。</summary>
    internal LanTransferChannel Channel { get; set; } = LanTransferChannel.Files;

    public bool IsGameMode => Channel == LanTransferChannel.Games;

    public bool IsFileMode => !IsGameMode;

    public string DescriptionText => IsGameMode ? Lang.LanTransfer_SendGameDescription : Lang.LanTransfer_SendDescription;

    public ObservableCollection<LanTransferSendItem> Games { get; } = [];

    public ObservableCollection<LanTransferSendItem> Files { get; } = [];

    public ObservableCollection<LanTransferPeerItem> Peers { get; } = [];

    public bool HasGame { get; set => SetProperty(ref field, value); }

    public bool HasNoGame { get; set => SetProperty(ref field, value); }

    public bool HasNoFile { get; set => SetProperty(ref field, value); }

    public bool IsSharing
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsNotSharing));
            }
        }
    }

    public bool IsNotSharing => !IsSharing;

    /// <summary>正在启动时不能重复点击。</summary>
    public bool CanStart { get; set => SetProperty(ref field, value); } = true;

    /// <summary>共享中，还没有设备连接。</summary>
    public bool IsWaiting { get; set => SetProperty(ref field, value); }

    /// <summary>对方找不到本机时可以检查什么，防火墙会拦截时不显示。</summary>
    public string? NotFoundHint { get; set => SetProperty(ref field, value); }

    /// <summary>Windows 防火墙会拦截其他电脑，不会拦截时为 <see langword="null"/>。</summary>
    public string? FirewallTitle { get; set => SetProperty(ref field, value); }

    public string? FirewallDescription { get; set => SetProperty(ref field, value); }

    public string? FirewallButtonText { get; set => SetProperty(ref field, value); }

    /// <summary>正在等待 UAC 时不能重复点击。</summary>
    public bool CanChangeFirewall { get; set => SetProperty(ref field, value); } = true;

    public string CodeText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>不要求验证码时，告诉用户旧版本和被单独断开的设备要输入什么；要求验证码时为 <see langword="null"/>。</summary>
    public string? CodeHint { get; set => SetProperty(ref field, value); }

    public string DeviceText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>共享期间一直有效的提醒。</summary>
    public string? WarningText { get; set => SetProperty(ref field, value); }

    /// <summary>上一次操作失败的原因。</summary>
    public string? ErrorText { get; set => SetProperty(ref field, value); }

    /// <summary>发送限速（MB/s），0 表示不限速，共享期间修改立即生效。</summary>
    public double SpeedLimit
    {
        get => AppConfig.LanTransferSpeedLimit;
        set
        {
            // 清空输入框时是 NaN
            int limit = double.IsNaN(value) ? 0 : (int)value;
            if (limit != AppConfig.LanTransferSpeedLimit)
            {
                AppConfig.LanTransferSpeedLimit = limit;
                _speedLimiter.BytesPerSecond = (long)limit << 20;
            }
            else if (limit == value)
            {
                return;
            }
            // 空白和小数要改成实际使用的值，另一个窗口也要更新；输入框正在改值，等它改完
            DispatcherQueue.TryEnqueue(() => SpeedLimitChanged?.Invoke());
        }
    }

    /// <summary>接收端要输入验证码才能连接，共享期间修改对之后连接的设备生效。</summary>
    public bool RequireCode
    {
        get => AppConfig.LanTransferRequireCode;
        set
        {
            if (value != AppConfig.LanTransferRequireCode)
            {
                AppConfig.LanTransferRequireCode = value;
                RequireCodeChanged?.Invoke();
            }
        }
    }

    /// <summary>有设备正在接收。</summary>
    public bool IsTransferring { get; private set; }

    private IEnumerable<LanTransferSendItem> Items => Games.Concat(Files);



    /// <summary>
    /// 窗口关闭时停止共享。
    /// </summary>
    public void Close()
    {
        _closed = true;
        _cts.Cancel();
        SpeedLimitChanged -= OnSpeedLimitChanged;
        RequireCodeChanged -= OnRequireCodeChanged;
        NetworkPicker.Close();
        StopSharing();
    }


    #region 内容


    private void LanTransferSendView_Loaded(object sender, RoutedEventArgs e)
    {
        // Loaded 可能不止一次触发
        if (_loaded)
        {
            return;
        }
        _loaded = true;
        SpeedLimitChanged += OnSpeedLimitChanged;
        RequireCodeChanged += OnRequireCodeChanged;
        if (IsFileMode)
        {
            HasNoFile = Files.Count == 0;
            return;
        }
        try
        {
            foreach ((GameId gameId, string path, Version version) in LanTransferGame.GetInstalledGames())
            {
                var item = new LanTransferShareItem(LanTransferItemKind.Game, $"{gameId.GameBiz.ToGameName()} {gameId.GameBiz.ToGameServerName()}", path)
                {
                    GameBiz = gameId.GameBiz.Value,
                    GameId = gameId.Id,
                    GameVersion = version.ToString(),
                    DiskId = DriveHelper.GetRotationalDiskId(path),
                };
                AddItem(Games, new LanTransferSendItem(item, gameId));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Load installed games to transfer");
        }
        HasGame = Games.Count > 0;
        HasNoGame = !HasGame;
        UpdateBlockedGames();
    }


    private void OnSpeedLimitChanged() => OnPropertyChanged(nameof(SpeedLimit));


    private async void OnRequireCodeChanged()
    {
        OnPropertyChanged(nameof(RequireCode));
        if (_server is not LanTransferServer server)
        {
            return;
        }
        try
        {
            server.RequiresCode = RequireCode;
            if (server.RequiresCode)
            {
                // 之前的验证码可能已经自动交给了接收端
                await Task.Run(server.RenewCode);
            }
        }
        catch (Exception ex)
        {
            // 计算期间停止了共享
            _logger.LogWarning(ex, "Renew LAN transfer code");
        }
        if (_server == server)
        {
            UpdateCodeText();
            UpdateWarning();
        }
    }


    private void AddItem(ObservableCollection<LanTransferSendItem> collection, LanTransferSendItem item)
    {
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LanTransferSendItem.IsChecked) or nameof(LanTransferSendItem.CanShare))
            {
                UpdateSharedItems();
            }
        };
        collection.Add(item);
        _ = LoadSizeAsync(item);
    }


    private async Task LoadSizeAsync(LanTransferSendItem item)
    {
        CancellationToken cancellationToken = _cts.Token;
        try
        {
            LanTransferShareItem shareItem = item.ShareItem;
            long size = await Task.Run(() => LanTransferScanner.Scan(shareItem.Kind, shareItem.Path, cancellationToken).Files.Sum(x => x.Size), cancellationToken);
            shareItem.TotalBytes = size;
            item.SizeText = LanTransferFormat.Size(size);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Compute size of {path}", item.Path);
            item.SizeText = "";
            item.BlockedText = ex.Message;
        }
    }


    /// <summary>
    /// 添加文件或文件夹，已经在列表里的跳过。
    /// </summary>
    /// <param name="paths">完整路径。</param>
    public async Task AddPathsAsync(IEnumerable<string> paths)
    {
        ErrorText = null;
        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || Files.Any(x => LanTransferGame.IsSamePath(x.Path, path)))
            {
                continue;
            }
            // 网络位置或休眠的磁盘可能很慢
            (bool isFolder, string? diskId) = await Task.Run(() => (Directory.Exists(path), DriveHelper.GetRotationalDiskId(path)));
            if (_closed)
            {
                return;
            }
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
            if (name.Length == 0)
            {
                // 磁盘根目录没有名字，用盘符
                name = path[..1];
            }
            var item = new LanTransferShareItem(isFolder ? LanTransferItemKind.Folder : LanTransferItemKind.File, name, path) { DiskId = diskId };
            AddItem(Files, new LanTransferSendItem(item) { IsChecked = true });
        }
        HasNoFile = Files.Count == 0;
        UpdateSharedItems();
    }


    private async void Button_AddFiles_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await AddPathsAsync(await FileDialogHelper.PickMultipleFilesAsync(XamlRoot));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Add files to transfer");
        }
    }


    private async void Button_AddFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await FileDialogHelper.PickFolderAsync(XamlRoot) is string path)
            {
                await AddPathsAsync([path]);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Add folder to transfer");
        }
    }


    private void Button_Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LanTransferSendItem item })
        {
            Files.Remove(item);
            HasNoFile = Files.Count == 0;
            UpdateSharedItems();
        }
    }


    /// <summary>
    /// 文件不完整的游戏暂时不能发送，正在进行的发送立即中断。
    /// </summary>
    public void UpdateBlockedGames()
    {
        foreach (LanTransferSendItem item in Games.ToList())
        {
            string? blockedText = LanTransferGame.GetBlockedText(item.GameId!, item.Path);
            if (blockedText is null && !item.CanShare)
            {
                if (LanTransferGame.GetVersion(item.Path) is not Version version)
                {
                    // 已经卸载
                    Games.Remove(item);
                    HasGame = Games.Count > 0;
                    HasNoGame = !HasGame;
                    UpdateSharedItems();
                    continue;
                }
                // 刚刚更新或接收完，版本和大小可能变了
                item.SetGameVersion(version);
                _ = LoadSizeAsync(item);
            }
            item.BlockedText = blockedText;
        }
    }


    /// <summary>
    /// 哪些设备还需要这些目录里的游戏。
    /// </summary>
    /// <param name="installPaths">游戏目录。</param>
    /// <returns>每个游戏一行：游戏名和设备名。</returns>
    public List<string> GetReceivers(IReadOnlyCollection<string> installPaths)
    {
        RefreshState();
        List<string> receivers = [];
        // 已经停止发送的不用再问
        foreach (LanTransferSendItem item in Games.Where(x => x.CanShare && installPaths.Any(path => LanTransferGame.IsSamePath(path, x.Path))))
        {
            List<string> devices = Peers.Where(x => x.NeedsItem(item.ShareItem)).Select(x => x.DeviceName).ToList();
            if (devices.Count > 0)
            {
                receivers.Add($"{item.FullName}  →  {string.Join(", ", devices)}");
            }
        }
        return receivers;
    }


    /// <summary>
    /// 共享期间增减内容立即生效，对方刷新后就能看到。
    /// </summary>
    private void UpdateSharedItems()
    {
        _server?.Items = GetSharedItems();
    }


    /// <summary>包括暂时不能发送的，正在接收的设备才能得知停止的原因。</summary>
    private List<LanTransferShareItem> GetSharedItems()
    {
        return Items.Where(x => x.IsChecked).Select(x => x.ShareItem).ToList();
    }


    #endregion



    #region 共享


    private async void Button_StartSharing_Click(object sender, RoutedEventArgs e)
    {
        ErrorText = null;
        WarningText = null;
        UpdateBlockedGames();
        List<LanTransferSendItem> items = Items.Where(x => x.IsChecked && x.CanShare).ToList();
        if (items.Count == 0)
        {
            ErrorText = Lang.LanTransfer_SelectContentToSend;
            return;
        }
        CanStart = false;
        try
        {
            foreach (LanTransferSendItem item in items)
            {
                // 打开窗口后游戏可能更新过
                if (item.GameId is not null && LanTransferGame.GetVersion(item.Path) is Version version)
                {
                    item.SetGameVersion(version);
                }
            }
            // 列表可能还没来得及更新，以现在的地址为准
            await NetworkPicker.ReloadAsync();
            if (!NetworkPicker.IsSelectedNetworkConnected)
            {
                ErrorText = string.Format(Lang.LanTransfer_NetworkUnavailable, NetworkPicker.SelectedNetwork?.Name);
                return;
            }
            _sharedNetwork = NetworkPicker.SelectedNetwork;
            _isNetworkLost = false;
            IPAddress? address = _sharedNetwork?.Address;
            LanTransferServer server = await Task.Run(() => LanTransferServer.Start(_logger, AppConfig.AppVersion, Channel, address, _speedLimiter, AppConfig.LanTransferRequireCode));
            if (_closed)
            {
                server.Dispose();
                return;
            }
            _server = server;
            // 启动期间可能在另一个窗口改过
            server.RequiresCode = RequireCode;
            UpdateSharedItems();
            UpdateCodeText();
            UpdateDeviceText();
            UpdateWarning();
            Peers.Clear();
            IsWaiting = true;
            IsSharing = true;
            _firewall = null;
            _firewallChecked = false;
            UpdateFirewallTip();
            _timer.Start();
            _ = CheckFirewallAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start LAN transfer sharing");
            ErrorText = string.Format(Lang.LanSync_StartSharingFailed, ex.Message);
        }
        finally
        {
            CanStart = true;
        }
    }


    private void UpdateCodeText()
    {
        if (_server?.Code is string code)
        {
            CodeText = $"{code[..3]} {code[3..]}";
            CodeHint = RequireCode ? null : string.Format(Lang.LanTransfer_CodeHint, CodeText);
        }
    }


    /// <summary>
    /// 设备名加上可以连接本机的地址，每个网络一行。
    /// </summary>
    private void UpdateDeviceText()
    {
        if (_server is LanTransferServer server)
        {
            IEnumerable<LanTransferNetwork> networks = _sharedNetwork is null ? NetworkPicker.Networks.Take(MaxDisplayAddresses) : [_sharedNetwork];
            IEnumerable<string> lines = networks.Select(x => $"{LanTransferSession.FormatEndPoint(x.Address, server.Port, Channel)}  ·  {LanTransferFormat.Network(x)}");
            DeviceText = string.Join('\n', lines.Prepend(server.DeviceName));
        }
    }


    private void UpdateWarning()
    {
        WarningText = _server switch
        {
            null => null,
            { IsLocked: true, RequiresCode: true } => Lang.LanTransfer_TooManyAttempts,
            _ when _isNetworkLost => string.Format(Lang.LanTransfer_NetworkLost, _sharedNetwork?.Name),
            { IsDiscoveryAvailable: false } => Lang.LanSync_DiscoveryUnavailable,
            _ => null,
        };
    }


    /// <summary>
    /// 共享期间拔插网线或更换了 Wi-Fi。在全部网络上共享时自动包含新的网络，只在指定网络上共享时要跟着它的新地址走。
    /// </summary>
    private void NetworkPicker_NetworksChanged(object? sender, EventArgs e)
    {
        if (_server is null)
        {
            return;
        }
        if (_sharedNetwork is not null)
        {
            LanTransferNetwork? current = _sharedNetwork.FindIn(NetworkPicker.Networks);
            if (current is null)
            {
                _isNetworkLost = true;
            }
            else if (_isNetworkLost || !current.Address.Equals(_sharedNetwork.Address))
            {
                try
                {
                    _server.Rebind(current.Address);
                    _isNetworkLost = false;
                }
                catch (Exception ex)
                {
                    // 保持断开的提醒，用户可以停止共享后重新开始
                    _logger.LogWarning(ex, "Share again on {address}", current.Address);
                    _isNetworkLost = true;
                }
            }
            _sharedNetwork = current ?? _sharedNetwork;
        }
        UpdateDeviceText();
        UpdateWarning();
        _ = CheckFirewallAsync();
    }


    private void Button_StopSharing_Click(object sender, RoutedEventArgs e) => StopSharing();


    private void StopSharing()
    {
        _timer.Stop();
        _server?.Dispose();
        _server = null;
        IsSharing = false;
        IsWaiting = false;
        IsTransferring = false;
        WarningText = null;
        UpdateFirewallTip();
        // 传完的留着给用户看结果，没传完的已经中断
        foreach (LanTransferPeerItem peer in Peers.Where(x => !x.Status.IsCompleted).ToList())
        {
            Peers.Remove(peer);
        }
        foreach (LanTransferPeerItem peer in Peers)
        {
            peer.CanDisconnect = false;
        }
    }


    /// <summary>
    /// 单独断开一台设备，验证码随之更换。
    /// </summary>
    private async void Button_DisconnectPeer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LanTransferPeerItem item } || _server is not LanTransferServer server)
        {
            return;
        }
        try
        {
            var dialog = new ContentDialog
            {
                Title = string.Format(Lang.LanTransfer_DisconnectPeerTitle, item.DeviceName),
                Content = new TextBlock { Text = Lang.LanTransfer_DisconnectPeerContent, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = Lang.LanTransfer_Disconnect,
                CloseButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = ActualTheme,
                XamlRoot = XamlRoot,
            };
            // 询问期间可能已经停止共享
            if (await dialog.ShowAsync() is not ContentDialogResult.Primary || _server != server)
            {
                return;
            }
            await Task.Run(() => server.Disconnect(item.Status));
            if (_server == server)
            {
                Peers.Remove(item);
                UpdateCodeText();
                RefreshState();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Disconnect LAN transfer device");
        }
    }


    /// <summary>
    /// 从共享服务读取最新状态。平时每秒读取一次，需要准确状态时也可以直接调用。
    /// </summary>
    public void RefreshState()
    {
        if (_server is null)
        {
            return;
        }
        IReadOnlyCollection<LanTransferPeerStatus> statuses = _server.Peers;
        // 断开后又重新连接的设备只留最近一次
        foreach (LanTransferPeerItem peer in Peers.Where(x => !statuses.Contains(x.Status)).ToList())
        {
            Peers.Remove(peer);
        }
        foreach (LanTransferPeerStatus status in statuses)
        {
            if (!Peers.Any(x => x.Status == status))
            {
                Peers.Add(new LanTransferPeerItem(status));
            }
        }
        foreach (LanTransferPeerItem peer in Peers)
        {
            bool wasTransferring = peer.IsTransferring, wasCompleted = peer.IsCompleted;
            peer.Update();
            if (peer.IsCompleted ? !wasCompleted : wasTransferring && !peer.IsTransferring)
            {
                NotifyResult(peer);
            }
        }
        IsTransferring = Peers.Any(x => x.IsTransferring);
        IsWaiting = Peers.Count == 0;
        UpdateFirewallTip();
        // 用户可能刚在 Windows 的提示或设置里放行
        if (FirewallTitle is not null && Environment.TickCount64 - _lastFirewallCheck >= FirewallCheckInterval)
        {
            _ = CheckFirewallAsync();
        }
        UpdateWarning();
        UpdateBlockedGames();
    }


    /// <summary>
    /// 用系统通知告知一台设备已经收完，或中途断开。
    /// </summary>
    private void NotifyResult(LanTransferPeerItem peer)
    {
        IEnumerable<string> names = peer.Status.ItemIds.Select(id => Items.FirstOrDefault(x => x.ShareItem.Id == id)?.FullName).OfType<string>();
        NotificationRequested?.Invoke(new SystemNotification
        {
            Title = string.Format(peer.IsCompleted ? Lang.LanTransfer_NotifySent : Lang.LanTransfer_NotifySendInterrupted, peer.DeviceName),
            Lines = [peer.IsCompleted ? string.Join(Lang.AutoSignInNotify_ListSeparator, names) : Lang.LanTransfer_NotifySendInterruptedContent],
            Tag = $"send_{peer.Status.ClientId}",
        });
    }


    #endregion



    #region 防火墙


    /// <summary>
    /// 检查 Windows 防火墙会不会拦截其他电脑连接本机。
    /// </summary>
    private async Task CheckFirewallAsync()
    {
        if (_isCheckingFirewall || _server is not LanTransferServer server)
        {
            return;
        }
        _isCheckingFirewall = true;
        try
        {
            IReadOnlyList<LanTransferNetwork> networks = _sharedNetwork is null ? NetworkPicker.Networks : [_sharedNetwork];
            LanTransferFirewallResult? result = null;
            try
            {
                result = await LanTransferFirewall.CheckAsync(networks, server.Port, Channel.DiscoveryPort);
                if (result.State != _firewall?.State)
                {
                    _logger.LogInformation("Windows Firewall for LAN transfer: {state} on {networks}.", result.State, string.Join(", ", result.Networks.Select(x => x.Name)));
                }
            }
            catch (Exception ex)
            {
                // 停用了防火墙服务，或被安全软件接管，查不到时只显示一般的提示
                _logger.LogWarning(ex, "Check Windows Firewall");
            }
            if (_server == server)
            {
                _firewall = result;
                _firewallChecked = true;
                UpdateFirewallTip();
            }
        }
        finally
        {
            _lastFirewallCheck = Environment.TickCount64;
            _isCheckingFirewall = false;
        }
    }


    /// <summary>
    /// 还没有设备连接时才提示，连上了说明没有被拦截。
    /// </summary>
    private void UpdateFirewallTip()
    {
        LanTransferFirewallState? state = IsWaiting && _firewallChecked ? _firewall?.State ?? LanTransferFirewallState.Allowed : null;
        bool isBlocked = state is LanTransferFirewallState.Blocked or LanTransferFirewallState.AllBlocked;
        if (isBlocked)
        {
            bool canAllow = state is LanTransferFirewallState.Blocked;
            string names = string.Join(", ", _firewall!.Networks.Select(x => x.Name).Distinct());
            FirewallTitle = string.Format(canAllow ? Lang.LanTransfer_FirewallBlocked : Lang.LanTransfer_FirewallAllBlocked, names);
            FirewallDescription = canAllow ? Lang.LanTransfer_FirewallBlockedDescription : Lang.LanTransfer_FirewallAllBlockedDescription;
            FirewallButtonText = canAllow ? Lang.LanTransfer_FirewallAllow : Lang.LanTransfer_FirewallOpenSettings;
        }
        else
        {
            FirewallTitle = null;
        }
        NotFoundHint = state is null || isBlocked ? null : _firewall is null ? Lang.LanTransfer_FirewallHint : Lang.LanTransfer_NotFoundHint;
    }


    private async void Button_Firewall_Click(object sender, RoutedEventArgs e)
    {
        ErrorText = null;
        CanChangeFirewall = false;
        try
        {
            if (_firewall?.State is LanTransferFirewallState.AllBlocked)
            {
                await Launcher.LaunchUriAsync(new Uri("windowsdefender://network"));
            }
            else if (await LanTransferFirewall.RequestAsync())
            {
                await CheckFirewallAsync();
                if (_firewall?.State is LanTransferFirewallState.Blocked)
                {
                    ErrorText = Lang.LanTransfer_FirewallAllowFailed;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Allow LAN transfer through Windows Firewall");
            ErrorText = Lang.LanTransfer_FirewallAllowFailed;
        }
        finally
        {
            CanChangeFirewall = true;
        }
    }


    #endregion


}
