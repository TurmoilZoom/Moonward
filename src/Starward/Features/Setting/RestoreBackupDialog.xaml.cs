using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Starward.Features.CloudBackup;
using Starward.Features.Database;
using Starward.Features.LanSync;
using Starward.Features.LanTransfer;
using Starward.Features.PlayTime;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Setting;

/// <summary>
/// 从备份还原：选备份位置里的备份、云端的备份或别处的文件，检查后按所选方式还原。
/// 覆盖还原要重启，由新进程在启动时完成；合并还原直接在这里做完。
/// 抽卡页的「下载」也用这个对话框，只列云端的备份（<see cref="CloudOnly"/>）。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class RestoreBackupDialog : ContentDialog
{

    private readonly ILogger<RestoreBackupDialog> _logger = AppConfig.GetLogger<RestoreBackupDialog>();

    private bool _loaded;

    /// <summary>检查超过这个时长才在原位显示进度，检查很快时界面完全不动。</summary>
    private const int CheckingIndicatorDelayMs = 300;

    /// <summary>每次选择都加一，检查完成时据此丢弃过期的结果。</summary>
    private int _prepareVersion;

    private PreparedBackup? _prepared;

    /// <summary>最近一次选择触发的检查。</summary>
    private Task? _prepareTask;

    private readonly CloudBackupService _cloudBackupService = AppConfig.GetService<CloudBackupService>();

    /// <summary>对话框关闭时取消读取云端列表。</summary>
    private readonly CancellationTokenSource _closeCts = new();

    /// <summary>换了选择或关闭对话框时，取消上一份云端备份的下载。</summary>
    private CancellationTokenSource? _downloadCts;

    /// <summary>已把副本交给重启后的新进程，关闭时不能删。</summary>
    private bool _handedOver;



    public RestoreBackupDialog()
    {
        this.InitializeComponent();
    }



    /// <summary>只列云端的备份，不列本机的、也不能选别处的文件。显示对话框前设置，调用方要先确认已经设置好云备份。</summary>
    public bool CloudOnly { get; set; }


    /// <summary>本次打开期间是否完成过合并还原，调用方据此刷新备份状态。</summary>
    public bool Merged { get; private set; }


    public ObservableCollection<RestoreBackupItem> Backups { get; } = new();


    public RestoreBackupItem? SelectedBackup
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _prepareTask = PrepareAsync(value);
            }
        }
    }


    /// <summary>0 = 恢复到备份时的状态，1 = 只补回缺少的记录。</summary>
    public int ModeIndex
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(RestoreButtonText));
            }
        }
    }


    public string TitleText => CloudOnly ? Lang.RestoreBackupDialog_TitleCloud : Lang.RestoreBackupDialog_Title;

    public string NoBackupText => CloudOnly ? Lang.RestoreBackupDialog_NoBackupInCloud : Lang.RestoreBackupDialog_NoBackup;

    public string RestoreButtonText => ModeIndex == 0 ? Lang.RestoreBackupDialog_RestoreAndRestart : Lang.FileSettingPage_Restore;

    public bool HasBackups { get; set => SetProperty(ref field, value); }

    public bool ShowNoBackupHint { get; set => SetProperty(ref field, value); }

    /// <summary>设置了云备份时列表固定用最大高度：云端的备份晚一步才加进来，免得对话框跟着变高。</summary>
    public double ListMinHeight { get; set => SetProperty(ref field, value); }

    /// <summary>列表的标题：设置了云备份时，里面还有云端的备份。</summary>
    public string BackupsHeader { get; set => SetProperty(ref field, value); } = Lang.RestoreBackupDialog_Backups;

    public bool ShowCloudStatus { get; set => SetProperty(ref field, value); }

    public string? CloudStatusText { get; set => SetProperty(ref field, value); }

    /// <summary>只列云端时读取失败的原因。</summary>
    public string? CloudErrorText { get; set => SetProperty(ref field, value); }

    public bool CanOperate { get; set => SetProperty(ref field, value); } = true;

    public bool CanRestore { get; set => SetProperty(ref field, value); }

    /// <summary>合并期间不能关闭：关闭会删掉正在读取的副本，也看不到结果。</summary>
    public bool CanClose { get; set => SetProperty(ref field, value); } = true;

    public bool IsBusy { get; set => SetProperty(ref field, value); }

    public string? ProgressText { get; set => SetProperty(ref field, value); }

    /// <summary>选中的备份检查了一会儿还没出结果。</summary>
    public bool IsChecking
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(PrepareResultOpacity));
            }
        }
    }

    /// <summary>检查中显示的文字，云端的备份要先下载。</summary>
    public string? CheckingText { get; set => SetProperty(ref field, value); }

    /// <summary>检查中隐去上一份的结果，但保留它占的高度。</summary>
    public double PrepareResultOpacity => IsChecking ? 0 : 1;

    public string? PreparedInfoText { get; set => SetProperty(ref field, value); }

    public bool PreparedIsLegacy { get; set => SetProperty(ref field, value); }

    /// <summary>选中的备份不能还原的原因。</summary>
    public string? PrepareErrorText { get; set => SetProperty(ref field, value); }

    public string? ResultText { get; set => SetProperty(ref field, value); }

    public string? ErrorText { get; set => SetProperty(ref field, value); }



    private async void ContentDialog_Loaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
        {
            return;
        }
        _loaded = true;
        bool cloud = CloudOnly || await Task.Run(() => CloudBackupService.IsConfigured);
        if (cloud)
        {
            BackupsHeader = CloudOnly ? Lang.RestoreBackupDialog_BackupsInCloud : Lang.RestoreBackupDialog_BackupsWithCloud;
            ListMinHeight = 216;
            ShowCloudStatus = true;
            CloudStatusText = Lang.RestoreBackupDialog_CloudLoading;
        }
        if (!CloudOnly)
        {
            try
            {
                List<BackupFileInfo> files = await Task.Run(DatabaseBackupService.ListBackups);
                foreach (BackupFileInfo file in files)
                {
                    Backups.Add(RestoreBackupItem.From(file));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "List database backups");
            }
        }
        // 有云备份时先留出列表的位置，等读完再判断有没有备份
        HasBackups = cloud || Backups.Count > 0;
        ShowNoBackupHint = !HasBackups;
        SelectedBackup = Backups.FirstOrDefault();
        if (cloud)
        {
            await LoadCloudBackupsAsync();
        }
    }


    /// <summary>
    /// 读取云端的备份，按时间插进列表。读取失败不影响本机的备份。
    /// </summary>
    private async Task LoadCloudBackupsAsync()
    {
        try
        {
            List<CloudBackupFile> files = await _cloudBackupService.ListAsync(_closeCts.Token);
            foreach (CloudBackupFile file in files)
            {
                var item = RestoreBackupItem.FromCloud(file);
                // 同一时间的本机备份排在前面，不用下载
                int index = 0;
                while (index < Backups.Count && Backups[index].Time >= item.Time)
                {
                    index++;
                }
                Backups.Insert(index, item);
            }
            CloudStatusText = string.Format(Lang.RestoreBackupDialog_CloudCount, files.Count);
            if (Backups.Count == 0)
            {
                HasBackups = false;
                ShowNoBackupHint = true;
                // 只列云端时，「云端有 0 份」和下面的提示重复
                ShowCloudStatus = !CloudOnly;
            }
            // 新电脑上只有云端的备份
            SelectedBackup ??= Backups.FirstOrDefault();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "List cloud backups");
            string message = string.Format(Lang.RestoreBackupDialog_CloudLoadFailed, CloudBackupService.GetErrorMessage(ex));
            if (CloudOnly)
            {
                HasBackups = false;
                ShowCloudStatus = false;
                CloudErrorText = message;
                return;
            }
            CloudStatusText = message;
            if (Backups.Count == 0)
            {
                HasBackups = false;
                ShowNoBackupHint = true;
            }
        }
    }



    /// <summary>
    /// 选别处的备份文件，加到列表最前面并选中。
    /// </summary>
    [RelayCommand]
    private async Task BrowseAsync()
    {
        try
        {
            string? file = await FileDialogHelper.PickSingleFileAsync(this.XamlRoot, ("7z", ".7z"), ("SQLite", ".db"));
            if (!File.Exists(file))
            {
                return;
            }
            RestoreBackupItem? existing = Backups.FirstOrDefault(x => string.Equals(x.FilePath, file, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                existing = RestoreBackupItem.FromFile(file);
                Backups.Insert(0, existing);
            }
            HasBackups = true;
            ShowNoBackupHint = false;
            SelectedBackup = existing;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pick backup file");
        }
    }



    /// <summary>
    /// 检查选中的备份：云端的先下载，然后解压、校验、升级到当前版本。换了选择时丢掉上一份副本。
    /// </summary>
    /// <remarks>
    /// 检查期间先留着上一份的结果和按钮状态，超过 <see cref="CheckingIndicatorDelayMs"/> 才换成进度，
    /// 以免检查只要几十毫秒时界面闪一下；这段时间里点还原，由 <see cref="RestoreAsync"/> 等检查完成。
    /// </remarks>
    /// <param name="item">选中的备份；为空时只清掉状态。</param>
    private async Task PrepareAsync(RestoreBackupItem? item)
    {
        int version = ++_prepareVersion;
        _downloadCts?.Cancel();
        _downloadCts = null;
        DatabaseBackupService.DeletePrepared(_prepared?.DatabaseFile);
        _prepared = null;
        ErrorText = null;
        ResultText = null;
        if (item is null)
        {
            CanRestore = false;
            IsChecking = false;
            SetPrepareResult(null, false, null);
            return;
        }
        CheckingText = item.CloudFile is null ? Lang.RestoreBackupDialog_Checking : Lang.RestoreBackupDialog_Downloading;
        var cts = new CancellationTokenSource();
        _downloadCts = cts;
        Task<PreparedBackup> task = Task.Run(() => PrepareCoreAsync(item, cts.Token));
        if (await Task.WhenAny(task, Task.Delay(CheckingIndicatorDelayMs)) != task && version == _prepareVersion)
        {
            IsChecking = true;
            CanRestore = false;
        }
        try
        {
            PreparedBackup prepared = await task;
            if (version != _prepareVersion)
            {
                // 检查期间又换了选择，这份已经没用了
                DatabaseBackupService.DeletePrepared(prepared.DatabaseFile);
                return;
            }
            _prepared = prepared;
            SetPrepareResult(GetInfoText(prepared), prepared.IsLegacy, null);
            CanRestore = true;
        }
        catch (OperationCanceledException)
        {
            // 下载时又换了选择，或对话框已关闭
        }
        catch (WebDavException ex)
        {
            if (version == _prepareVersion)
            {
                _logger.LogWarning(ex, "Download cloud backup {file}", item.Title);
                SetPrepareResult(null, false, CloudBackupService.GetErrorMessage(ex));
                CanRestore = false;
            }
        }
        catch (DatabaseBackupException ex)
        {
            if (version == _prepareVersion)
            {
                _logger.LogWarning(ex, "Backup {file} can not be restored: {kind}", item.FilePath, ex.Kind);
                SetPrepareResult(null, false, GetErrorMessage(ex.Kind));
                CanRestore = false;
            }
        }
        catch (Exception ex)
        {
            if (version == _prepareVersion)
            {
                _logger.LogError(ex, "Prepare backup {file}", item.FilePath);
                SetPrepareResult(null, false, string.Format(Lang.RestoreBackupDialog_Error_Failed, ex.Message));
                CanRestore = false;
            }
        }
        finally
        {
            if (version == _prepareVersion)
            {
                IsChecking = false;
            }
        }
    }


    /// <summary>
    /// 取得备份文件并准备还原用的副本。在后台线程调用。
    /// </summary>
    /// <param name="item">选中的备份。</param>
    /// <param name="cancellationToken">取消下载。</param>
    /// <returns>准备好的副本。</returns>
    private async Task<PreparedBackup> PrepareCoreAsync(RestoreBackupItem item, CancellationToken cancellationToken)
    {
        if (item.CloudFile is not CloudBackupFile cloudFile)
        {
            return DatabaseBackupService.PrepareRestore(item.FilePath);
        }
        string file = await _cloudBackupService.DownloadAsync(cloudFile, cancellationToken).ConfigureAwait(false);
        try
        {
            return DatabaseBackupService.PrepareRestore(file);
        }
        finally
        {
            CloudBackupService.DeleteTempFile(file);
        }
    }


    /// <summary>
    /// 一次换掉备份下方显示的检查结果，几行在同一轮布局里一起变化。
    /// </summary>
    /// <param name="info">备份信息；检查失败时为空。</param>
    /// <param name="legacy">是否显示旧版整库备份的说明。</param>
    /// <param name="error">不能还原的原因；检查通过时为空。</param>
    private void SetPrepareResult(string? info, bool legacy, string? error)
    {
        PreparedInfoText = info;
        PreparedIsLegacy = legacy;
        PrepareErrorText = error;
    }



    /// <summary>
    /// 按所选方式还原：覆盖还原交给重启后的新进程，合并还原在后台做完后显示补回的条数。
    /// </summary>
    [RelayCommand]
    private async Task RestoreAsync()
    {
        // 刚换了选择、检查还没出结果时按钮仍可点，等这次检查完成再继续
        if (_prepared is null && _prepareTask is { IsCompleted: false } pending)
        {
            await pending;
        }
        if (_prepared is not PreparedBackup prepared)
        {
            // 检查失败时原因已经显示在备份下方
            if (PrepareErrorText is null)
            {
                ErrorText = Lang.RestoreBackupDialog_SelectBackupFirst;
            }
            return;
        }
        ErrorText = null;
        ResultText = null;
        if (ModeIndex == 0)
        {
            if (!await WaitForUploadAsync())
            {
                return;
            }
            // 记录进程还在往时长表里写，整表替换会和它打架
            if (PlayTimeRecordService.IsAnyRecorderRunning())
            {
                ErrorText = Lang.RestoreBackupDialog_Error_RecorderRunning;
                return;
            }
            if (!await LanTransferWindow.ConfirmExitAsync())
            {
                return;
            }
            try
            {
                AppInstance.GetCurrent().UnregisterKey();
                DatabaseBackupService.RestartToRestore(prepared);
                _handedOver = true;
                // 即将自行拉起新进程，不能在退出时应用更新，否则会与新实例争用 current\
                App.Current.Exit(applyPendingUpdate: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Restart to restore backup");
                ErrorText = string.Format(Lang.RestoreBackupDialog_Error_Failed, ex.Message);
            }
            return;
        }

        CanOperate = false;
        CanRestore = false;
        CanClose = false;
        IsBusy = true;
        ProgressText = Lang.RestoreBackupDialog_Merging;
        try
        {
            LanSyncCounts result = await Task.Run(() => DatabaseBackupService.ApplyMerge(prepared.DatabaseFile));
            Merged = true;
            ResultText = result.Total == 0
                ? Lang.RestoreBackupDialog_MergeNothingNew
                : string.Format(Lang.RestoreBackupDialog_MergeCompleted, result.Gacha, result.GameRecord, result.PlayTime);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Merge records from backup");
            ErrorText = string.Format(Lang.RestoreBackupDialog_Error_Failed, ex.Message);
        }
        finally
        {
            IsBusy = false;
            CanOperate = true;
            CanClose = true;
            CanRestore = _prepared is not null;
        }
    }


    /// <summary>
    /// 覆盖还原要重启，会中断正在上传的备份，先等它结束。等待时可以关掉对话框，放弃这次还原。
    /// </summary>
    /// <returns>可以继续为 true；等待时关掉了对话框为 false。</returns>
    private async Task<bool> WaitForUploadAsync()
    {
        if (!_cloudBackupService.IsUploading)
        {
            return true;
        }
        CanOperate = false;
        CanRestore = false;
        IsBusy = true;
        ProgressText = Lang.CloudBackup_Uploading;
        try
        {
            await _cloudBackupService.WaitForUploadAsync(_closeCts.Token);
            // 上传结束的同时关掉了对话框，副本已经删除
            return !_closeCts.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            IsBusy = false;
            CanOperate = true;
            CanRestore = _prepared is not null;
        }
    }



    /// <summary>
    /// 备份信息：时间、程序版本、电脑名，旧备份只有时间。
    /// </summary>
    private static string GetInfoText(PreparedBackup prepared)
    {
        var parts = new List<string> { string.Format(Lang.RestoreBackupDialog_CreatedAt, prepared.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss")) };
        if (!string.IsNullOrWhiteSpace(prepared.AppVersion))
        {
            parts.Add($"Moonward {prepared.AppVersion}");
        }
        if (!string.IsNullOrWhiteSpace(prepared.MachineName))
        {
            parts.Add(string.Format(Lang.RestoreBackupDialog_FromMachine, prepared.MachineName));
        }
        return string.Join(" · ", parts);
    }


    private static string GetErrorMessage(DatabaseBackupErrorKind kind)
    {
        return kind switch
        {
            DatabaseBackupErrorKind.Corrupted => Lang.RestoreBackupDialog_Error_Corrupted,
            DatabaseBackupErrorKind.NewerVersion => Lang.RestoreBackupDialog_Error_NewerVersion,
            DatabaseBackupErrorKind.StarwardDatabase => Lang.RestoreBackupDialog_Error_Starward,
            _ => Lang.RestoreBackupDialog_Error_InvalidFile,
        };
    }



    private void Button_Close_Click(object sender, RoutedEventArgs e)
    {
        this.Hide();
    }


    /// <summary>
    /// 按 Esc 也会关闭对话框，合并期间一并拦下。
    /// </summary>
    private void ContentDialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        args.Cancel = !CanClose;
    }


    private void ContentDialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        // 让还在检查的那次结果作废，它完成后会自己删掉副本
        _prepareVersion++;
        _downloadCts?.Cancel();
        _closeCts.Cancel();
        if (!_handedOver)
        {
            DatabaseBackupService.DeletePrepared(_prepared?.DatabaseFile);
            _prepared = null;
        }
    }

}



/// <summary>
/// 还原对话框列表里的一项。
/// </summary>
/// <remarks>XAML 生成的类型信息要求无参构造与可写属性，不能用 required / init。</remarks>
public sealed class RestoreBackupItem
{

    /// <summary>本机的备份文件，云端的备份为空。</summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>云端的备份，选中后才下载；本机的备份为 null。</summary>
    internal CloudBackupFile? CloudFile { get; set; }

    /// <summary>备份时间，用来排序；用户从别处选的、取不到时间的文件排在最前。</summary>
    internal DateTime Time { get; set; } = DateTime.MaxValue;

    /// <summary>备份时间，取不到时为文件名。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>类型 · 大小 · 所在目录。</summary>
    public string Description { get; set; } = string.Empty;


    internal static RestoreBackupItem From(BackupFileInfo file)
    {
        string kind = GetKindText(file.Kind);
        if (file.IsLegacy && file.Kind is not BackupKind.LegacyAuto)
        {
            kind = $"{kind} · {Lang.DatabaseBackup_LegacyFormat}";
        }
        return new RestoreBackupItem
        {
            FilePath = file.Path,
            Time = file.Time,
            Title = file.Time.ToString("yyyy-MM-dd HH:mm:ss"),
            Description = $"{kind} · {FormatSize(file.Size)} · {Path.GetDirectoryName(file.Path)}",
        };
    }


    /// <summary>
    /// 云端的备份：云端 · 类型 · 大小 · 来自哪台电脑。
    /// </summary>
    internal static RestoreBackupItem FromCloud(CloudBackupFile file)
    {
        var parts = new List<string> { Lang.RestoreBackupDialog_Cloud, GetKindText(file.Kind) };
        if (file.Size is long size)
        {
            parts.Add(FormatSize(size));
        }
        if (!string.IsNullOrEmpty(file.Device))
        {
            parts.Add(string.Format(Lang.RestoreBackupDialog_FromMachine, file.Device));
        }
        return new RestoreBackupItem
        {
            CloudFile = file,
            Time = file.Time,
            Title = file.Time.ToString("yyyy-MM-dd HH:mm:ss"),
            Description = string.Join(" · ", parts),
        };
    }


    /// <summary>
    /// 用户从别处选的文件：认得出命名的按备份显示，否则显示文件名。
    /// </summary>
    internal static RestoreBackupItem FromFile(string file)
    {
        long size = new FileInfo(file).Length;
        if (DatabaseBackupNaming.TryParse(Path.GetFileName(file), out DateTime time, out BackupKind kind, out bool legacy))
        {
            return From(new BackupFileInfo(file, time, kind, legacy, size));
        }
        return new RestoreBackupItem
        {
            FilePath = file,
            Title = Path.GetFileName(file),
            Description = $"{FormatSize(size)} · {Path.GetDirectoryName(file)}",
        };
    }


    private static string GetKindText(BackupKind kind)
    {
        return kind switch
        {
            BackupKind.BeforeUpgrade => Lang.DatabaseBackup_Kind_BeforeUpgrade,
            BackupKind.BeforeRestore => Lang.DatabaseBackup_Kind_BeforeRestore,
            BackupKind.BeforeLanSync => Lang.DatabaseBackup_Kind_BeforeLanSync,
            BackupKind.LegacyAuto => Lang.DatabaseBackup_Kind_LegacyAuto,
            _ => Lang.DatabaseBackup_Kind_Manual,
        };
    }


    private static string FormatSize(long bytes)
    {
        if (bytes < 1L << 20)
        {
            return $"{bytes / 1024.0:F1} KB";
        }
        return $"{bytes / (double)(1 << 20):F1} MB";
    }

}
