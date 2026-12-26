using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Starward.Features.LanTransfer;
using Starward.Features.RPC;
using Starward.Frameworks;
using Starward.Helpers;
using Starward.RPC.GameInstall;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.System;


namespace Starward.Features.Setting;

public sealed partial class DownloadSetting : PageBase
{

    private readonly ILogger<DownloadSetting> _logger = AppConfig.GetLogger<DownloadSetting>();



    public DownloadSetting()
    {
        this.InitializeComponent();
        InitializeDefaultInstallPath();
    }




    #region 默认安装文件夹



    /// <summary>
    /// 默认安装文件夹
    /// </summary>
    public string? DefaultInstallPath { get; set => SetProperty(ref field, value); }



    /// <summary>
    /// 初始化默认安装路径
    /// </summary>
    private void InitializeDefaultInstallPath()
    {
        try
        {
            string? path = AppConfig.DefaultGameInstallationPath;
            if (Directory.Exists(path))
            {
                DefaultInstallPath = path;
            }
            else
            {
                AppConfig.DefaultGameInstallationPath = null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Get default intall path");
        }
    }



    /// <summary>
    /// 更改默认安装路径
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task ChangeDefaultInstallPathAsync()
    {
        try
        {
            var path = await FileDialogHelper.PickFolderAsync(this.XamlRoot);
            if (Directory.Exists(path))
            {
                DefaultInstallPath = path;
                AppConfig.DefaultGameInstallationPath = path;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change default install path");
        }
    }



    /// <summary>
    /// 打开默认安装路径
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task OpenDefaultInstallPathAsync()
    {
        try
        {
            if (Directory.Exists(DefaultInstallPath))
            {
                await Launcher.LaunchUriAsync(new Uri(DefaultInstallPath));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open default install path");
        }
    }



    /// <summary>
    /// 删除默认安装路径
    /// </summary>
    [RelayCommand]
    private void DeleteDefaultInstallPath()
    {
        DefaultInstallPath = null;
        AppConfig.DefaultGameInstallationPath = null;
    }



    #endregion




    #region 硬链接



    /// <summary>
    /// 更新游戏时直接一并更新与它硬链接的其他区服，不再询问
    /// </summary>
    public bool UpdateHardLinkedGamesTogether
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.UpdateHardLinkedGamesTogether = value;
            }
        }
    } = AppConfig.UpdateHardLinkedGamesTogether;



    #endregion




    #region 下载限速



    /// <summary>
    /// 下载限速
    /// </summary>
    public int SpeedLimit
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.SpeedLimitKBPerSecond = value;
                _ = SetRateLimiterAsync(value);
            }
        }
    } = AppConfig.SpeedLimitKBPerSecond;



    private async Task SetRateLimiterAsync(int value)
    {
        try
        {
            if (RpcService.CheckRpcServerRunning())
            {
                var client = RpcService.CreateRpcClient<GameInstaller.GameInstallerClient>();
                int limit = Math.Clamp(value * 1024, 0, int.MaxValue);
                await client.SetRateLimiterAsync(new RateLimiterMessage { BytesPerSecond = limit }, deadline: DateTime.UtcNow.AddSeconds(3));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Set rate limiter");
        }
    }


    #endregion




    #region 局域网传输



    /// <summary>
    /// 把已安装的游戏传给局域网内的其他电脑
    /// </summary>
    [RelayCommand]
    private void SendGames()
    {
        try
        {
            LanTransferWindow.OpenSendGames();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open LAN transfer window to send games");
        }
    }



    /// <summary>
    /// 从局域网内的其他电脑接收游戏
    /// </summary>
    [RelayCommand]
    private void ReceiveGames()
    {
        try
        {
            LanTransferWindow.OpenReceiveGames();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open LAN transfer window to receive games");
        }
    }


    #endregion




}
