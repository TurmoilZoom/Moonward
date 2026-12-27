using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Starward.Core.HoYoPlay;
using Starward.Features.GameInstall;
using Starward.Features.GameLauncher;
using Starward.Features.Notification;
using Starward.Helpers;
using Starward.RPC.GameInstall;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 局域网传输的接收页：连接正在共享的设备，选择要接收的内容和保存位置。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class LanTransferReceiveView : UserControl
{

    /// <summary>两端都是固态硬盘时的并行数，用来填满小文件之间的空隙；机械硬盘并行读写反而更慢。</summary>
    private const int Parallelism = 4;

    private readonly ILogger<LanTransferReceiveView> _logger = AppConfig.GetLogger<LanTransferReceiveView>();

    private readonly DispatcherQueueTimer _timer;

    /// <summary>关闭窗口时取消搜索、连接和传输。</summary>
    private readonly CancellationTokenSource _closeCancellation = new();

    private CancellationTokenSource? _receiveCancellation;

    private LanTransferSession? _session;

    private LanTransferReceiver? _receiver;

    private LanTransferSpeedMeter _speed = new();

    private bool _searched;

    /// <summary>改选网络后取消还没结束的搜索。</summary>
    private CancellationTokenSource? _searchCancellation;

    /// <summary>现在填写的验证码是给哪个目标的，见 <see cref="TargetKey"/>。</summary>
    private string? _codeTarget;

    /// <summary>尝试连接后得知需要验证码的目标，见 <see cref="TargetKey"/>。</summary>
    private string? _codeRequiredTarget;

    /// <summary>从安装游戏页面打开时要接收的游戏。</summary>
    private GameId? _targetGameId;

    /// <summary>用户在安装游戏页面选择的安装位置，没有选过时为 <see langword="null"/>。</summary>
    private string? _targetGamePath;


    public LanTransferReceiveView()
    {
        this.InitializeComponent();
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(500);
        _timer.Tick += (_, _) => UpdateProgress();
    }


    /// <summary>需要在窗口里弹出提示时触发，参数是提示文字和是否为错误。</summary>
    public event Action<string, bool>? MessageRequested;

    /// <summary>接收完成或中断，用户没在看窗口时用系统通知告知。</summary>
    internal event Action<SystemNotification>? NotificationRequested;


    #region Property


    /// <summary>传输的用途，要在加载前设置。</summary>
    internal LanTransferChannel Channel { get; set; } = LanTransferChannel.Files;

    public string DescriptionText => Channel == LanTransferChannel.Games ? string.Format(Lang.LanTransfer_ReceiveGameDescription, Lang.Common_Setting, Lang.SettingPage_Download, Lang.LanTransfer_GameTitle, Lang.LanTransfer_Send) : Lang.LanTransfer_ReceiveDescription;

    public ObservableCollection<LanTransferPeer> Peers { get; } = [];

    public ObservableCollection<LanTransferReceiveItem> Items { get; } = [];

    public LanTransferPeer? SelectedPeer { get; set { if (SetProperty(ref field, value)) { OnTargetChanged(); } } }

    public bool HasPeers { get; set => SetProperty(ref field, value); }

    public bool ShowNoDeviceHint { get; set => SetProperty(ref field, value); }

    public bool HasNoItem { get; set => SetProperty(ref field, value); }

    public string ManualAddress { get; set { if (SetProperty(ref field, value)) { OnTargetChanged(); } } } = "";

    public string Code { get; set => SetProperty(ref field, value); } = "";

    /// <summary>要连接的目标需要用户输入验证码。手动填写的地址要连过一次才知道。</summary>
    public bool IsCodeNeeded => TargetKey is string key && (key == _codeRequiredTarget || (ManualAddress.Trim().Length == 0 && SelectedPeer is { IsOpen: false }));

    /// <summary>要连接的目标，没有选择时为 <see langword="null"/>。对方重新开始共享后会改变。</summary>
    private string? TargetKey => ManualAddress.Trim() is { Length: > 0 } address ? address : SelectedPeer?.ShareId ?? SelectedPeer?.EndPoint.ToString();

    public bool IsSearching { get; set => SetProperty(ref field, value); }

    public bool IsConnecting { get; set { if (SetProperty(ref field, value)) { OnStateChanged(); } } }

    public bool IsConnected { get; set { if (SetProperty(ref field, value)) { OnStateChanged(); } } }

    /// <summary>正在刷新对方共享的内容。</summary>
    public bool IsRefreshing { get; set { if (SetProperty(ref field, value)) { OnStateChanged(); } } }

    /// <summary>正在对照或传输。</summary>
    public bool IsReceiving { get; set { if (SetProperty(ref field, value)) { OnStateChanged(); } } }

    public bool IsNotConnected => !IsConnected;

    public bool IsNotReceiving => !IsReceiving;

    public bool CanConnect => !IsConnecting;

    public bool CanOperate => !IsReceiving && !IsRefreshing;

    public string ConnectedText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>实际使用的本机网络。</summary>
    public string? ConnectedNetworkText { get; set => SetProperty(ref field, value); }

    public bool ProgressIsIndeterminate { get; set => SetProperty(ref field, value); }

    public double ProgressValue { get; set => SetProperty(ref field, value); }

    public string ProgressText { get; set => SetProperty(ref field, value); } = "";

    public string? CurrentFileText { get; set => SetProperty(ref field, value); }

    public string? ErrorText { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 换了目标后，原来填写的验证码不再有用。断开后重新连接同一次共享时保留，不用再输入。
    /// </summary>
    private void OnTargetChanged()
    {
        // 更换设备列表时会短暂没有选中的设备
        if (TargetKey is string key && key != _codeTarget)
        {
            _codeTarget = key;
            Code = "";
        }
        OnPropertyChanged(nameof(IsCodeNeeded));
    }


    private void OnStateChanged()
    {
        OnPropertyChanged(nameof(IsNotConnected));
        OnPropertyChanged(nameof(IsNotReceiving));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanOperate));
        foreach (LanTransferReceiveItem item in Items)
        {
            item.CanEdit = CanOperate;
        }
    }


    #endregion



    /// <summary>
    /// 窗口关闭时中断传输。
    /// </summary>
    public void Close()
    {
        _closeCancellation.Cancel();
        _timer.Stop();
        NetworkPicker.Close();
    }



    #region 连接


    /// <summary>
    /// 第一次切换到接收页时自动搜索。不在打开窗口时就搜索，免得只想发送的用户也看到防火墙提示。
    /// </summary>
    public void OnShown()
    {
        if (!_searched)
        {
            _ = SearchAsync();
        }
    }


    private void Button_Search_Click(object sender, RoutedEventArgs e) => _ = SearchAsync();


    private void NetworkPicker_SelectionChanged(object? sender, EventArgs e)
    {
        // 列表里的设备是从别的网络搜到的
        SetPeers([]);
        _ = SearchAsync();
    }


    /// <summary>
    /// 插上网线或连上 Wi-Fi 后自动再搜一次。
    /// </summary>
    private void NetworkPicker_NetworksChanged(object? sender, EventArgs e)
    {
        if (_searched && !IsConnected && !IsConnecting)
        {
            _ = SearchAsync();
        }
    }


    /// <summary>
    /// 搜索设备，上一次搜索还没结束时重新开始。
    /// </summary>
    private async Task SearchAsync()
    {
        _searched = true;
        _searchCancellation?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_closeCancellation.Token);
        _searchCancellation = cancellation;
        IsSearching = true;
        ShowNoDeviceHint = false;
        try
        {
            List<LanTransferPeer> peers = await LanTransferDiscovery.DiscoverAsync(Channel, NetworkPicker.SelectedNetwork, cancellation.Token);
            if (_searchCancellation == cancellation)
            {
                SetPeers(peers);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Discover LAN transfer devices");
        }
        finally
        {
            if (_searchCancellation == cancellation)
            {
                _searchCancellation = null;
                IsSearching = false;
                ShowNoDeviceHint = Peers.Count == 0;
            }
        }
    }


    private void SetPeers(List<LanTransferPeer> peers)
    {
        LanTransferPeer? selected = SelectedPeer;
        Peers.Clear();
        foreach (LanTransferPeer peer in peers)
        {
            Peers.Add(peer);
        }
        HasPeers = Peers.Count > 0;
        // 只有一台时直接选中，点「连接」就能连上
        SelectedPeer = Peers.FirstOrDefault(x => selected is not null && (x.EndPoint.Equals(selected.EndPoint) || (x.ShareId is not null && x.ShareId == selected.ShareId))) ?? (Peers.Count == 1 ? Peers[0] : null);
    }


    private void TextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter && CanConnect)
        {
            e.Handled = true;
            _ = ConnectAsync();
        }
    }


    private void Button_Connect_Click(object sender, RoutedEventArgs e) => _ = ConnectAsync();


    /// <summary>
    /// 点击设备直接连接，需要验证码时先等用户输入。
    /// </summary>
    private void ListView_Peers_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LanTransferPeer peer || !CanConnect)
        {
            return;
        }
        // 填写的地址优先于选中的设备，点了设备就是不用那个地址了
        ManualAddress = "";
        SelectedPeer = peer;
        if (!peer.IsOpen && GetCode() is null)
        {
            ErrorText = null;
            FocusCode();
            return;
        }
        _ = ConnectAsync();
    }


    /// <summary>
    /// 输入框刚刚显示，要等布局完成才能取得焦点。
    /// </summary>
    private void FocusCode() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => TextBox_Code.Focus(FocusState.Programmatic));


    /// <summary>
    /// 用户输入的验证码。
    /// </summary>
    /// <returns>没有输入完整时为 <see langword="null"/>。</returns>
    private string? GetCode()
    {
        string code = new(Code.Where(char.IsAsciiDigit).ToArray());
        return code.Length == LanTransferProtocol.CodeLength ? code : null;
    }


    private async Task ConnectAsync()
    {
        ErrorText = null;
        string address = ManualAddress.Trim();
        if (address.Length == 0 && SelectedPeer is null)
        {
            ErrorText = Lang.LanSync_SelectDeviceFirst;
            return;
        }
        // 没有输入也先连接：对方可能刚改成不要求验证码，仍要求的话会得到 CodeRequired
        string? code = IsCodeNeeded ? GetCode() : null;
        string? target = TargetKey;
        // 正在进行的搜索结束时会更换列表，先记下选中的设备
        LanTransferPeer? peer = SelectedPeer;
        string displayName = address.Length > 0 ? address : peer!.DeviceName;
        IsConnecting = true;
        try
        {
            CancellationToken cancellationToken = _closeCancellation.Token;
            await NetworkPicker.ReloadAsync();
            LanTransferNetwork? network = NetworkPicker.SelectedNetwork;
            if (!NetworkPicker.IsSelectedNetworkConnected)
            {
                ErrorText = string.Format(Lang.LanTransfer_NetworkUnavailable, network?.Name);
                return;
            }
            // 手动输入的地址优先：用户填了就是想用它
            LanTransferRoute route = address.Length > 0
                ? await LanTransferSession.ResolveAsync(address, Channel, network, cancellationToken)
                : new LanTransferRoute(peer!.EndPoint, peer.Network, network is not null);
            LanTransferSession session = await Task.Run(() => LanTransferSession.ConnectAsync(route, code, cancellationToken), cancellationToken);
            List<LanTransferItemInfo> items = await session.GetItemsAsync(cancellationToken);
            _session = session;
            Items.Clear();
            UpdateItems(items);
            ConnectedText = string.Format(Lang.LanTransfer_ConnectedTo, session.DeviceName);
            ConnectedNetworkText = NetworkPicker.Networks.FirstOrDefault(x => x.Address.Equals(session.LocalAddress)) is LanTransferNetwork used ? LanTransferFormat.Network(used) : null;
            IsConnected = true;
            if (code is null)
            {
                // 对方之前要求验证码，现在不要求了
                _codeRequiredTarget = null;
                OnPropertyChanged(nameof(IsCodeNeeded));
            }
        }
        catch (OperationCanceledException) { }
        catch (LanTransferException ex) when (ex.Kind is LanTransferErrorKind.CodeRequired)
        {
            // 手动填写的地址，或搜索之后对方才要求验证码
            _codeRequiredTarget = target;
            OnPropertyChanged(nameof(IsCodeNeeded));
            ErrorText = Lang.LanSync_EnterCodeFirst;
            FocusCode();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Connect to LAN transfer device {name}", displayName);
            ErrorText = GetErrorText(ex, displayName);
        }
        finally
        {
            IsConnecting = false;
        }
    }


    private void Button_Disconnect_Click(object sender, RoutedEventArgs e)
    {
        Disconnect();
        ErrorText = null;
    }


    /// <summary>
    /// 回到选择设备的状态。
    /// </summary>
    private void Disconnect()
    {
        _session = null;
        Items.Clear();
        IsConnected = false;
        _ = SearchAsync();
    }


    /// <summary>
    /// 显示失败原因。对方重新开始共享，或单独断开了本机时，回到连接页重新连接。
    /// </summary>
    /// <param name="ex">失败原因。</param>
    /// <param name="deviceName">对方的名字。</param>
    /// <param name="stay">留在当前页，不回到连接页。</param>
    private void ShowError(Exception ex, string deviceName, bool stay = false)
    {
        if (!stay && ex is LanTransferException { Kind: LanTransferErrorKind.InvalidCode or LanTransferErrorKind.Restarted or LanTransferErrorKind.Locked or LanTransferErrorKind.Removed })
        {
            // 对方已经换了验证码
            Code = "";
            Disconnect();
        }
        ErrorText = GetErrorText(ex, deviceName);
    }


    private async void Button_RefreshItems_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !CanOperate)
        {
            return;
        }
        ErrorText = null;
        IsRefreshing = true;
        try
        {
            UpdateItems(await _session.GetItemsAsync(_closeCancellation.Token));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Refresh LAN transfer items");
            ShowError(ex, _session.DeviceName);
        }
        finally
        {
            IsRefreshing = false;
        }
    }


    /// <summary>
    /// 按对方给出的内容更新列表，仍在共享的保留选择、保存位置和结果。
    /// </summary>
    private void UpdateItems(List<LanTransferItemInfo> infos)
    {
        List<LanTransferReceiveItem> items = [];
        foreach (LanTransferItemInfo info in infos.Where(x => Channel.Accepts(x.Kind)))
        {
            if (Items.FirstOrDefault(x => x.Info.Id == info.Id) is LanTransferReceiveItem existing)
            {
                existing.UpdateInfo(info);
                if (existing.GameId is not null && !existing.CanOpen)
                {
                    UpdateGameHint(existing);
                }
                items.Add(existing);
                continue;
            }
            var item = new LanTransferReceiveItem(info);
            if (item.GameId is null && !LanTransferPath.IsValidName(info.Name))
            {
                // 名字会用作本机的文件名，不合规的不接收
                _logger.LogWarning("LAN transfer item is ignored because of its name: {name}", info.Name);
                continue;
            }
            SetDefaultPath(item, items);
            items.Add(item);
        }
        Items.Clear();
        foreach (LanTransferReceiveItem item in items)
        {
            Items.Add(item);
        }
        HasNoItem = Items.Count == 0;
        if (Items.Count == 1)
        {
            Items[0].IsChecked = true;
        }
        SelectTargetGame();
        OnStateChanged();
    }


    #endregion



    #region 保存位置


    /// <summary>
    /// 从安装游戏页面打开：对方共享了这个游戏时直接勾选，并保存到用户在那里选择的位置。
    /// </summary>
    /// <param name="gameId">要接收的游戏。</param>
    /// <param name="path">用户选择的安装位置，没有选过时为 <see langword="null"/>。</param>
    internal void SetTargetGame(GameId gameId, string? path)
    {
        if (IsReceiving)
        {
            return;
        }
        _targetGameId = gameId;
        _targetGamePath = path;
        SelectTargetGame();
    }


    private void SelectTargetGame()
    {
        if (_targetGameId is null || Items.FirstOrDefault(x => x.GameId?.GameBiz == _targetGameId.GameBiz) is not LanTransferReceiveItem item)
        {
            return;
        }
        item.IsChecked = true;
        if (_targetGamePath is not null)
        {
            SetGamePath(item, _targetGamePath);
        }
        // 只用一次，之后刷新列表时保留用户的改动
        _targetGameId = null;
    }


    private static void SetGamePath(LanTransferReceiveItem item, string path)
    {
        item.TargetPath = path;
        UpdateGameHint(item);
    }


    /// <summary>
    /// 保存位置已经装有游戏时说明会怎样处理，对方的版本更旧时提醒。
    /// </summary>
    private static void UpdateGameHint(LanTransferReceiveItem item)
    {
        Version? installed = LanTransferGame.GetVersion(item.TargetPath);
        item.Hint = installed is null ? null
            : item.IsOlderThan(installed) ? string.Format(Lang.LanTransfer_OlderVersionHint, installed, item.Info.GameVersion)
            : Lang.LanTransfer_GameInstalledHint;
    }


    private static void SetDefaultPath(LanTransferReceiveItem item, List<LanTransferReceiveItem> others)
    {
        if (item.GameId is not null)
        {
            SetGamePath(item, LanTransferGame.GetDefaultPath(item.GameId));
        }
        else
        {
            SetPathInFolder(item, GetDownloadsFolder(), others);
        }
    }


    /// <summary>
    /// 把文件或文件夹保存到指定的文件夹里。对方可能共享了两个同名的，后面的加上序号。
    /// </summary>
    private static void SetPathInFolder(LanTransferReceiveItem item, string folder, IEnumerable<LanTransferReceiveItem> others)
    {
        string name = item.Info.Name;
        bool isFile = item.Info.Kind is LanTransferItemKind.File;
        string path = Path.GetFullPath(Path.Combine(folder, name));
        for (int i = 2; others.Any(x => x != item && LanTransferGame.IsSamePath(x.TargetPath, path)); i++)
        {
            string numbered = isFile ? $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}" : $"{name} ({i})";
            path = Path.GetFullPath(Path.Combine(folder, numbered));
        }
        item.TargetPath = path;
    }


    private static string GetDownloadsFolder()
    {
        try
        {
            return Shell32.KNOWNFOLDERID.FOLDERID_Downloads.FullPath();
        }
        catch (Exception)
        {
            return Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }


    private async void Button_ChangePath_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { DataContext: LanTransferReceiveItem item })
            {
                return;
            }
            string? current = Path.GetDirectoryName(item.TargetPath);
            string? folder = await FileDialogHelper.PickFolderAsync(XamlRoot, Directory.Exists(current) ? current : null);
            if (!Directory.Exists(folder) || !item.CanEdit)
            {
                return;
            }
            item.ClearResult();
            if (item.GameId is not null)
            {
                SetGamePath(item, LanTransferGame.GetPathInFolder(item.GameId, folder));
            }
            else
            {
                SetPathInFolder(item, folder, Items);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Change LAN transfer target path");
        }
    }


    private async void Button_OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { DataContext: LanTransferReceiveItem item } && Directory.Exists(item.TargetFolder))
            {
                await Launcher.LaunchFolderPathAsync(item.TargetFolder);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open LAN transfer target folder");
        }
    }


    #endregion



    #region 接收


    private async void Button_StartReceive_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !CanOperate)
        {
            return;
        }
        ErrorText = null;
        foreach (LanTransferReceiveItem item in Items)
        {
            item.ClearResult();
        }
        List<LanTransferReceiveItem> selected = Items.Where(x => x.IsChecked).ToList();
        if (selected.Count == 0)
        {
            ErrorText = Lang.LanTransfer_SelectContentToReceive;
            return;
        }
        LanTransferSession session = _session;
        _receiveCancellation = CancellationTokenSource.CreateLinkedTokenSource(_closeCancellation.Token);
        CancellationToken cancellationToken = _receiveCancellation.Token;
        IsReceiving = true;
        List<LanTransferTarget> targets = [];
        LanTransferPlan? plan = null;
        string? failure = null;
        try
        {
            if (!await CheckTargetsAsync(selected) || !await ConfirmOlderVersionAsync(selected, cancellationToken))
            {
                return;
            }
            // 本机可能正在把同一个游戏发送给别的电脑
            using IDisposable? change = await LanTransferWindow.BeginGameChangeAsync([.. selected.Where(x => x.GameId is not null).Select(x => x.TargetPath)]);
            if (change is null)
            {
                return;
            }
            bool isRotational = session.IsRotational || await Task.Run(() => selected.Any(x => DriveHelper.GetRotationalDiskId(x.TargetPath) is not null), cancellationToken);
            _receiver = new LanTransferReceiver(_logger, session, isRotational ? 1 : Parallelism);
            _speed = new LanTransferSpeedMeter();
            UpdateProgress();
            _timer.Start();
            targets = await Task.Run(() => CreateTargets(selected), cancellationToken);
            plan = await _receiver.PrepareAsync(targets, cancellationToken);
            int overwrites = plan.Overwrites.Count();
            if (overwrites > 0)
            {
                bool? overwrite = await ConfirmOverwriteAsync(overwrites, cancellationToken);
                if (overwrite is null)
                {
                    return;
                }
                if (overwrite is false)
                {
                    plan.SkipOverwrites();
                }
            }
            _logger.LogInformation("LAN transfer from {device}: {count} files, {bytes} bytes, {links} shared with other servers, rotational: {rotational}.", session.DeviceName, plan.Files.Count(), plan.Files.Where(x => x.LinkSource is null).Sum(x => x.Size), plan.Files.Count(x => x.LinkSource is not null), isRotational);
            // 每收完一个游戏就登记，后面的中断了也不影响前面的
            var completed = new Progress<LanTransferTarget>(x => OnTargetCompleted(selected[targets.IndexOf(x)], x));
            await _receiver.ReceiveAsync(plan, completed, cancellationToken);
            for (int i = 0; i < selected.Count; i++)
            {
                if (!targets[i].IsCompleted)
                {
                    ShowResult(selected[i], targets[i]);
                }
            }
        }
        catch (OperationCanceledException)
        {
            ErrorText = Lang.LanTransfer_Canceled;
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Receive from LAN transfer device");
            // 这次把游戏更新到一半时留在这一页，否则看不到下面的提示和修复按钮；再点一次开始接收时才回到连接页
            ShowError(ex, session.DeviceName, plan is not null && targets.Where((x, i) => selected[i].PreviousVersion is not null && x.IsIncomplete).Any());
            failure = ErrorText;
        }
        finally
        {
            _timer.Stop();
            _receiver?.Dispose();
            _receiver = null;
            for (int i = 0; i < targets.Count; i++)
            {
                ShowIncompleteGame(selected[i], targets[i]);
            }
            _receiveCancellation.Dispose();
            _receiveCancellation = null;
            IsReceiving = false;
        }
        NotifyResult(session.DeviceName, selected, failure);
    }


    /// <summary>
    /// 确定各项内容的保存位置，以及能和哪些区服共用文件。
    /// </summary>
    private static List<LanTransferTarget> CreateTargets(List<LanTransferReceiveItem> items)
    {
        List<LanTransferTarget> targets = [];
        foreach (LanTransferReceiveItem item in items)
        {
            bool canLink = item.GameId is not null && LanTransferGame.CanLink(item.GameId, item.TargetPath);
            targets.Add(new LanTransferTarget(item.Info, item.TargetPath)
            {
                CanLink = canLink,
                // 这次一起接收的区服里，旧文件马上要被替换，不能共用
                LinkFolders = canLink ? LanTransferGame.GetOtherServerFolders(item.GameId!, item.TargetPath).Where(path => !items.Any(x => LanTransferGame.IsSamePath(x.TargetPath, path))).ToList() : [],
            });
        }
        return targets;
    }


    /// <summary>
    /// 用系统通知告知这次接收的结果。
    /// </summary>
    /// <param name="deviceName">对方的名字。</param>
    /// <param name="items">这次接收的内容。</param>
    /// <param name="failure">中断的原因，没有中断时为 <see langword="null"/>。</param>
    private void NotifyResult(string deviceName, List<LanTransferReceiveItem> items, string? failure)
    {
        List<LanTransferReceiveItem> failed = items.Where(x => x.ErrorText is not null).ToList();
        (string title, List<string> lines) = failure is not null ? (Lang.LanTransfer_NotifyReceiveInterrupted, [failure])
                                           : failed.Count > 0 ? (Lang.LanTransfer_NotifyReceivedPartly, failed.Select(x => $"{x.FullName}  ·  {x.ErrorText}").ToList())
                                           : (Lang.LanTransfer_NotifyReceived, (List<string>)[string.Join(Lang.AutoSignInNotify_ListSeparator, items.Select(x => x.FullName))]);
        NotificationRequested?.Invoke(new SystemNotification
        {
            Title = string.Format(title, deviceName),
            Lines = lines,
            Tag = "receive",
        });
    }


    private void Button_CancelReceive_Click(object sender, RoutedEventArgs e) => _receiveCancellation?.Cancel();


    /// <summary>
    /// 开始前检查保存位置，问题写在对应的内容下面。
    /// </summary>
    /// <returns>全部可以保存。</returns>
    private async Task<bool> CheckTargetsAsync(List<LanTransferReceiveItem> items)
    {
        bool result = true;
        foreach (LanTransferReceiveItem item in items.Where(x => x.GameId is not null))
        {
            item.PreviousVersion = LanTransferGame.GetVersion(item.TargetPath);
            item.ErrorText = await LanTransferGame.CheckPathAsync(item.GameId!, item.TargetPath);
            result &= item.ErrorText is null;
        }
        return result;
    }


    /// <summary>
    /// 对方的游戏版本比本机的旧时，让用户决定。
    /// </summary>
    /// <returns>是否继续接收。</returns>
    private async Task<bool> ConfirmOlderVersionAsync(List<LanTransferReceiveItem> items, CancellationToken cancellationToken)
    {
        List<string> lines = items.Where(x => x.PreviousVersion is not null && x.IsOlderThan(x.PreviousVersion))
                                  .Select(x => $"{x.Name} {x.Icon?.ServerName}:  {x.PreviousVersion}  →  {x.Info.GameVersion}")
                                  .ToList();
        if (lines.Count == 0)
        {
            return true;
        }
        var dialog = new ContentDialog
        {
            Title = Lang.LanTransfer_OlderVersionTitle,
            Content = new TextBlock { Text = $"{string.Join('\n', lines)}\n\n{Lang.LanTransfer_OlderVersionContent}", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Lang.LanTransfer_ReceiveAnyway,
            CloseButtonText = Lang.Common_Cancel,
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot,
        };
        return await dialog.ShowAsync().AsTask(cancellationToken) is ContentDialogResult.Primary;
    }


    /// <summary>
    /// 目标文件夹里已有同名但内容不同的文件时，让用户决定。
    /// </summary>
    /// <returns>是否覆盖，取消时为 <see langword="null"/>。</returns>
    private async Task<bool?> ConfirmOverwriteAsync(int count, CancellationToken cancellationToken)
    {
        var dialog = new ContentDialog
        {
            Title = Lang.LanTransfer_OverwriteTitle,
            Content = new TextBlock { Text = string.Format(Lang.LanTransfer_OverwriteContent, count.ToString("N0")), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Lang.ImageBatchConvertWindow_Overwrite,
            SecondaryButtonText = Lang.LanTransfer_KeepExistingFiles,
            CloseButtonText = Lang.Common_Cancel,
            DefaultButton = ContentDialogButton.Secondary,
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot,
        };
        ContentDialogResult result = await dialog.ShowAsync().AsTask(cancellationToken);
        return result switch
        {
            ContentDialogResult.Primary => true,
            ContentDialogResult.Secondary => false,
            _ => null,
        };
    }


    private void OnTargetCompleted(LanTransferReceiveItem item, LanTransferTarget target)
    {
        try
        {
            ShowResult(item, target);
        }
        catch (Exception ex)
        {
            // 由消息循环直接调用，不能让异常逃出去
            _logger.LogError(ex, "Show result of LAN transfer to {path}", target.Path);
            item.ErrorText = string.Format(Lang.LanTransfer_Error_Failed, ex.Message);
        }
    }


    /// <summary>
    /// 显示一项内容的结果；游戏收完后登记为安装位置。
    /// </summary>
    private void ShowResult(LanTransferReceiveItem item, LanTransferTarget target)
    {
        if (target.IsBusy)
        {
            item.ErrorText = item.GameId is null ? Lang.LanTransfer_Error_NotFound : Lang.LanTransfer_Error_GameBusy;
            return;
        }
        item.CanOpen = true;
        List<string> results = [], errors = [];
        int unfinished = target.UnfinishedFiles.Count();
        if (unfinished > 0)
        {
            errors.Add(string.Format(Lang.LanTransfer_ItemFailed, unfinished.ToString("N0")));
        }
        else
        {
            int finished = target.FinishedFiles.Count(), linked = target.LinkedFiles.Count();
            results.Add(string.Format(Lang.LanTransfer_ItemCompleted, (finished - linked).ToString("N0"), target.UnchangedFiles.Count.ToString("N0")));
            if (linked > 0)
            {
                results.Add(string.Format(Lang.LanTransfer_ItemLinked, linked.ToString("N0"), LanTransferFormat.Size(target.LinkedFiles.Sum(x => x.Size))));
            }
        }
        if (target.InaccessibleCount > 0)
        {
            errors.Add(string.Format(Lang.LanTransfer_ItemInaccessible, target.InaccessibleCount.ToString("N0")));
        }
        if (target.SkippedCount > 0)
        {
            results.Add(string.Format(Lang.LanTransfer_ItemSkipped, target.SkippedCount.ToString("N0")));
        }
        if (item.GameId is not null && unfinished == 0)
        {
            if (LanTransferGame.Register(item.GameId, item.TargetPath, out string? existingPath))
            {
                WeakReferenceMessenger.Default.Send(new GameInstallPathChangedMessage());
                results.Add(Lang.LanTransfer_RepairHint);
                item.CanRepair = true;
            }
            else
            {
                results.Add(string.Format(Lang.LanTransfer_GameKeptPath, existingPath));
            }
        }
        item.ResultText = results.Count > 0 ? string.Join('\n', results) : null;
        item.ErrorText = errors.Count > 0 ? string.Join('\n', errors) : null;
        item.Hint = null;
    }


    /// <summary>
    /// 更新已装有的游戏时没有收完，新旧文件混在一起：说明情况，可以改用官方清单修复。
    /// </summary>
    private static void ShowIncompleteGame(LanTransferReceiveItem item, LanTransferTarget target)
    {
        if (item.GameId is not null && item.PreviousVersion is not null && target.IsIncomplete)
        {
            item.ErrorText = item.ErrorText is null ? Lang.LanTransfer_GameIncomplete : $"{item.ErrorText}\n{Lang.LanTransfer_GameIncomplete}";
            item.CanRepair = LanTransferGame.IsSamePath(GameLauncherService.GetGameInstallPath(item.GameId), item.TargetPath);
        }
    }


    private async void Button_Repair_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LanTransferReceiveItem { GameId: not null } item })
        {
            return;
        }
        try
        {
            item.CanRepair = false;
            GameInstallContext? task = await LanTransferGame.StartRepairAsync(item.GameId, item.TargetPath, item.PreviousVersion);
            if (task is null)
            {
                item.CanRepair = true;
                return;
            }
            WeakReferenceMessenger.Default.Send(new GameInstallTaskStartedMessage(task));
            MessageRequested?.Invoke(Lang.LanTransfer_RepairStarted, false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Repair game after LAN transfer");
            item.CanRepair = true;
            MessageRequested?.Invoke(ex.Message, true);
        }
    }


    private void UpdateProgress()
    {
        if (_receiver?.Progress is not LanTransferProgress progress)
        {
            return;
        }
        long total = progress.TotalBytes, finished = Math.Clamp(progress.FinishedBytes, 0, Math.Max(0, total));
        ProgressIsIndeterminate = progress.Stage is LanTransferStage.Listing || total == 0;
        ProgressValue = total > 0 ? finished * 100d / total : 0;
        string bytes = $"{LanTransferFormat.Size(finished)} / {LanTransferFormat.Size(total)}";
        if (progress.Stage is LanTransferStage.Transferring)
        {
            long speed = _speed.Update(progress.NetworkBytes);
            string text = $"{bytes}  ·  {LanTransferFormat.Size(speed)}/s";
            if (speed > 0)
            {
                TimeSpan remaining = TimeSpan.FromSeconds((total - finished) / (double)speed);
                text += $"  ·  {(int)remaining.TotalHours:00}:{remaining:mm\\:ss}";
            }
            ProgressText = text;
        }
        else
        {
            ProgressText = progress.Stage is LanTransferStage.Listing ? Lang.LanTransfer_ReadingList : $"{Lang.LanTransfer_Comparing}  {bytes}";
        }
        CurrentFileText = progress.CurrentFile;
    }


    private static string GetErrorText(Exception ex, string deviceName)
    {
        if (ex is not LanTransferException e)
        {
            return string.Format(Lang.LanTransfer_Error_Failed, ex.Message);
        }
        return e.Kind switch
        {
            LanTransferErrorKind.InvalidAddress => Lang.LanSync_Error_InvalidAddress,
            LanTransferErrorKind.ConnectFailed => string.Format(Lang.LanSync_Error_ConnectFailed, deviceName),
            LanTransferErrorKind.InvalidCode => Lang.LanSync_Error_InvalidCode,
            LanTransferErrorKind.Restarted => string.Format(Lang.LanTransfer_Error_Restarted, deviceName),
            LanTransferErrorKind.Locked => Lang.LanTransfer_Error_Locked,
            LanTransferErrorKind.Removed => string.Format(Lang.LanTransfer_Error_Removed, deviceName),
            LanTransferErrorKind.ProtocolMismatch => Lang.LanSync_Error_ProtocolMismatch,
            LanTransferErrorKind.Disconnected => Lang.LanTransfer_Error_Disconnected,
            LanTransferErrorKind.NotFound or LanTransferErrorKind.ItemBusy => Lang.LanTransfer_Error_NotFound,
            LanTransferErrorKind.DiskFull when e.RequiredBytes > 0 => string.Format(Lang.LanTransfer_Error_DiskFull, LanTransferFormat.Size(e.RequiredBytes), LanTransferFormat.Size(e.AvailableBytes)),
            LanTransferErrorKind.TargetBusy => Lang.LanTransfer_GameIsReceiving,
            LanTransferErrorKind.AccessDenied => $"{Lang.InstallGameDialog_NoWritePermissionPleaseRestartAsAdministrator}\n{e.LocalPath}",
            _ => string.Format(Lang.LanTransfer_Error_Failed, e.Message),
        };
    }


    #endregion


}
