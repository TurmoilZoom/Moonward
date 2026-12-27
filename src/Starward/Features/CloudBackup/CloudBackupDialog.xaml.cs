using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.CloudBackup;

/// <summary>
/// 云备份设置：填写 WebDAV 服务器与账号。测试与保存各是一个按钮，不测试也能保存。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class CloudBackupDialog : ContentDialog
{

    private readonly ILogger<CloudBackupDialog> _logger = AppConfig.GetLogger<CloudBackupDialog>();

    private readonly CloudBackupService _cloudBackupService = AppConfig.GetService<CloudBackupService>();

    /// <summary>对话框关闭时取消还在进行的测试。</summary>
    private readonly CancellationTokenSource _closeCts = new();


    public CloudBackupDialog()
    {
        Server = AppConfig.CloudBackupServer ?? "";
        UserName = AppConfig.CloudBackupUserName ?? "";
        Folder = AppConfig.CloudBackupFolder ?? CloudBackupService.DefaultFolder;
        UpdateSavedState();
        this.InitializeComponent();
        InitializeProviderMenu();
    }



    public string DescriptionText => string.Format(Lang.CloudBackup_DialogDescription, CloudBackupNaming.KeepCount);

    /// <summary>地址下面的说明：选了自己搭的服务时，提示把模板改掉。</summary>
    public string ServerHintText => WebDavProvider.HasPlaceholder(Server) ? Lang.CloudBackup_ServerTemplateHint : Lang.CloudBackup_ServerHint;


    public string Server
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                IsHttp = WebDavClient.TryParseServer(value, out Uri server) && server.Scheme == Uri.UriSchemeHttp;
                OnPropertyChanged(nameof(ServerHintText));
            }
        }
    } = "";

    /// <summary>填的是不加密的 http 地址。</summary>
    public bool IsHttp { get; set => SetProperty(ref field, value); }

    public string UserName { get; set => SetProperty(ref field, value); } = "";

    public string Folder { get; set => SetProperty(ref field, value); } = "";

    public bool CanOperate { get; set => SetProperty(ref field, value); } = true;

    public bool IsConfigured { get; set => SetProperty(ref field, value); }

    public string PasswordPlaceholder { get; set => SetProperty(ref field, value); } = "";

    public bool IsTesting { get; set => SetProperty(ref field, value); }

    public string? ResultText { get; set => SetProperty(ref field, value); }

    public string? ErrorText { get; set => SetProperty(ref field, value); }



    /// <summary>
    /// 填充常见网盘的菜单：先是地址固定的，分割线后是自己搭的服务。
    /// </summary>
    private void InitializeProviderMenu()
    {
        bool separated = false;
        foreach (WebDavProvider provider in WebDavProvider.All)
        {
            if (provider.IsTemplate && !separated)
            {
                MenuFlyout_Provider.Items.Add(new MenuFlyoutSeparator());
                separated = true;
            }
            var item = new MenuFlyoutItem { Text = GetProviderName(provider), Tag = provider };
            if (!provider.IsTemplate)
            {
                item.KeyboardAcceleratorTextOverride = new Uri(provider.Address).Host;
            }
            item.Click += MenuFlyoutItem_Provider_Click;
            MenuFlyout_Provider.Items.Add(item);
        }
    }


    /// <summary>
    /// 服务的显示名称。各语言写法相同的品牌名不进词条。
    /// </summary>
    private static string GetProviderName(WebDavProvider provider) => provider.Id switch
    {
        WebDavProvider.Nutstore => Lang.CloudBackup_Provider_Nutstore,
        WebDavProvider.Pan123 => Lang.CloudBackup_Provider_123Pan,
        WebDavProvider.YandexDisk => Lang.CloudBackup_Provider_YandexDisk,
        WebDavProvider.Synology => Lang.CloudBackup_Provider_Synology,
        _ => provider.Id,
    };


    /// <summary>
    /// 填入选中服务的地址。模板选中要改的主机部分，固定地址接着填账号。
    /// </summary>
    private void MenuFlyoutItem_Provider_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: WebDavProvider provider })
        {
            return;
        }
        ErrorText = null;
        ResultText = null;
        Server = provider.Address;
        // 菜单收起时焦点会回到按钮，排到它之后再移动
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            int index = TextBox_Server.Text.IndexOf(WebDavProvider.HostPlaceholder, StringComparison.Ordinal);
            if (index < 0)
            {
                TextBox_UserName.Focus(FocusState.Programmatic);
                return;
            }
            TextBox_Server.Focus(FocusState.Programmatic);
            TextBox_Server.Select(index, WebDavProvider.HostPlaceholder.Length);
        });
    }



    /// <summary>
    /// 按已保存的内容更新占位文字与「停用」按钮。
    /// </summary>
    private void UpdateSavedState()
    {
        IsConfigured = CloudBackupService.IsConfigured;
        PasswordPlaceholder = IsConfigured ? Lang.CloudBackup_PasswordSaved : "";
    }



    /// <summary>
    /// 用填写的内容测试能否连上并写入，不保存。
    /// </summary>
    [RelayCommand]
    private async Task TestAsync()
    {
        ErrorText = null;
        ResultText = null;
        if (!TryCreateConfig(out CloudBackupConfig? config, out string? error))
        {
            ErrorText = error;
            return;
        }
        CanOperate = false;
        IsTesting = true;
        try
        {
            await CloudBackupService.TestAsync(config!, _closeCts.Token);
            // 测试通过不等于已保存，填的内容和已保存的不同时要说清楚
            bool saved = CloudBackupService.TryGetConfig(out CloudBackupConfig? current) && current == config;
            ResultText = saved ? Lang.CloudBackup_TestPassed : Lang.CloudBackup_TestPassedNotSaved;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Test cloud backup server");
            ErrorText = CloudBackupService.GetErrorMessage(ex);
        }
        finally
        {
            IsTesting = false;
            CanOperate = true;
        }
    }


    /// <summary>
    /// 保存填写的内容，只检查格式，不连接服务器。
    /// </summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorText = null;
        ResultText = null;
        if (!TryCreateConfig(out CloudBackupConfig? config, out string? error))
        {
            ErrorText = error;
            return;
        }
        CanOperate = false;
        try
        {
            await Task.Run(() => _cloudBackupService.Save(config!));
            Server = config!.Server.AbsoluteUri;
            Folder = config.Folder;
            PasswordBox_Password.Password = "";
            UpdateSavedState();
            ResultText = Lang.CloudBackup_Saved;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save cloud backup settings");
            ErrorText = ex.Message;
        }
        finally
        {
            CanOperate = true;
        }
    }


    /// <summary>
    /// 检查填写的内容。密码留空表示沿用已保存的。
    /// </summary>
    /// <param name="config">填写的设置。</param>
    /// <param name="error">不能保存的原因。</param>
    /// <returns>可以拿去测试或保存时返回 true。</returns>
    private bool TryCreateConfig(out CloudBackupConfig? config, out string? error)
    {
        config = null;
        error = null;
        CloudBackupService.TryGetConfig(out CloudBackupConfig? saved);
        string userName = UserName.Trim();
        string password = PasswordBox_Password.Password;
        if (string.IsNullOrWhiteSpace(Server) || userName.Length == 0 || (string.IsNullOrWhiteSpace(password) && saved is null))
        {
            error = Lang.CloudBackup_Error_MissingFields;
            return false;
        }
        if (WebDavProvider.HasPlaceholder(Server))
        {
            error = Lang.CloudBackup_ServerTemplateHint;
            return false;
        }
        if (!WebDavClient.TryParseServer(Server, out Uri server))
        {
            error = Lang.CloudBackup_Error_InvalidServer;
            return false;
        }
        if (string.IsNullOrWhiteSpace(password))
        {
            // 已保存的密码只能发给原来的服务器
            if (saved is null || saved.UserName != userName || !IsSameHost(saved.Server, server))
            {
                error = Lang.CloudBackup_Error_PasswordNeeded;
                return false;
            }
            password = saved.Password;
        }
        config = new CloudBackupConfig(server, WebDavClient.NormalizeFolder(Folder), userName, password);
        return true;
    }


    /// <summary>
    /// 协议、主机、端口都相同。从 https 换成 http 也算不同，免得已保存的密码变成明文发送。
    /// </summary>
    private static bool IsSameHost(Uri a, Uri b)
    {
        return Uri.Compare(a, b, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
    }



    /// <summary>
    /// 停用云备份，清除本机保存的地址与密码，云端的备份不动。
    /// </summary>
    [RelayCommand]
    private async Task TurnOffAsync()
    {
        ErrorText = null;
        ResultText = null;
        CanOperate = false;
        try
        {
            await Task.Run(_cloudBackupService.TurnOff);
        }
        finally
        {
            CanOperate = true;
        }
        Server = "";
        UserName = "";
        Folder = CloudBackupService.DefaultFolder;
        PasswordBox_Password.Password = "";
        UpdateSavedState();
        ResultText = Lang.CloudBackup_TurnedOff;
    }



    private void Button_Close_Click(object sender, RoutedEventArgs e)
    {
        this.Hide();
    }


    /// <summary>
    /// 写入 Windows 凭据要一会儿，保存完再关闭，打开对话框的地方才能读到新的设置。
    /// </summary>
    private async void ContentDialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (SaveCommand.ExecutionTask is { IsCompleted: false } saving)
        {
            ContentDialogClosingDeferral deferral = args.GetDeferral();
            await saving;
            deferral.Complete();
        }
    }


    private void ContentDialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        _closeCts.Cancel();
    }

}
