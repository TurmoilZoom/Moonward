using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Starward.Features.Codec;
using Starward.Features.GameSelector;
using Starward.Features.ScreenRecord;
using Starward.Features.Screenshot;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Starward.Features.VideoTrim;

/// <summary>视频剪辑：预览并选出要保留的一段，不重新编码，可以另存为或覆盖原文件。</summary>
[INotifyPropertyChanged]
public sealed partial class VideoTrimWindow : WindowEx
{

    private const string GlyphPlay = "\uE768", GlyphPause = "\uE769", GlyphVolume = "\uE767", GlyphMute = "\uE74F";

    private const int MinWindowWidth = 800, MinWindowHeight = 520;

    private readonly ILogger<VideoTrimWindow> _logger = AppConfig.GetLogger<VideoTrimWindow>();

    private readonly DispatcherQueueTimer _positionTimer;

    private MediaPlayer? _player;
    private MediaSource? _mediaSource;

    /// <summary>当前播放器用的音频设备。</summary>
    private string? _audioDeviceId;

    /// <summary>默认音频设备不能用、换了别的设备时一直静音，免得声音从意料之外的设备里出来。</summary>
    private bool _forceMute;

    private bool _isMuted;

    private Mp4File? _file;
    private string? _filePath;

    /// <summary>换文件或关闭窗口时取消，用来丢弃上一个文件还没做完的事。</summary>
    private CancellationTokenSource _openCancellation = new();
    private CancellationTokenSource? _saveCancellation;

    private double _minimumSizeScale;
    private bool _closed;


    public VideoTrimWindow()
    {
        this.InitializeComponent();
        _positionTimer = DispatcherQueue.CreateTimer();
        _positionTimer.Interval = TimeSpan.FromMilliseconds(33);
        _positionTimer.Tick += (_, _) => OnPositionTick();
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        RootGrid.RequestedTheme = ShouldAppsUseDarkMode() ? ElementTheme.Dark : ElementTheme.Light;
        SystemBackdrop = new MicaBackdrop();
        AdaptTitleBarButtonColorToActuallTheme();
        SetIcon();
        UpdateMinimumSize();
        CenterInScreen(1000, 720);
        UpdateTexts();
    }


    #region Property


    public string TitleText { get; set => SetProperty(ref field, value); } = Lang.VideoTrimWindow_Title;

    /// <summary>已打开视频。</summary>
    public bool CanEdit { get; set { if (SetProperty(ref field, value)) { OnStateChanged(); } } }

    public bool IsLoading { get; set { if (SetProperty(ref field, value)) { OnStateChanged(); } } }

    public bool IsSaving { get; set { if (SetProperty(ref field, value)) { OnStateChanged(); } } }

    /// <summary>不能预览画面，但仍可以剪辑。</summary>
    public bool PreviewFailed { get; set { if (SetProperty(ref field, value)) { OnStateChanged(); } } }

    public double SaveProgress { get; set => SetProperty(ref field, value); }

    public bool ShowEmpty => !CanEdit && !IsLoading;

    /// <summary>加载时也显示，覆盖后重新打开同一个视频时布局不会跳动。</summary>
    public bool ShowEditor => !ShowEmpty;

    public bool CanOperate => CanEdit && !IsSaving;

    public bool CanPlay => CanOperate && !PreviewFailed;

    /// <summary>保留整段时没有可剪的。</summary>
    public bool CanSave => CanOperate && _file is not null && (Timeline.Start > _file.KeyFrames[0] || Timeline.End < _file.Duration);

    public string StartText { get; set => SetProperty(ref field, value); }

    public string EndText { get; set => SetProperty(ref field, value); }

    public string PositionText { get; set => SetProperty(ref field, value); }

    public string SelectionText { get; set => SetProperty(ref field, value); }

    /// <summary>说明开头为什么会跳着移动。</summary>
    public string KeyFrameHint { get; set => SetProperty(ref field, value); }

    public string PlayPauseGlyph { get; set => SetProperty(ref field, value); } = GlyphPlay;

    public string MuteGlyph { get; set => SetProperty(ref field, value); } = GlyphVolume;


    private void OnStateChanged()
    {
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowEditor));
        OnPropertyChanged(nameof(CanOperate));
        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(CanSave));
    }


    #endregion


    #region Window


    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        RootGrid.XamlRoot.Changed += XamlRoot_Changed;
    }


    private void RootGrid_Unloaded(object sender, RoutedEventArgs e)
    {
        _closed = true;
        _saveCancellation?.Cancel();
        CloseVideo();
        _openCancellation.Cancel();
    }


    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        UpdateMinimumSize();
    }


    /// <summary>最小尺寸按物理像素计，窗口移到缩放不同的显示器后要重新换算。</summary>
    private void UpdateMinimumSize()
    {
        double scale = UIScale;
        if (scale != _minimumSizeScale && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            _minimumSizeScale = scale;
            presenter.PreferredMinimumWidth = (int)Math.Ceiling(MinWindowWidth * scale);
            presenter.PreferredMinimumHeight = (int)Math.Ceiling(MinWindowHeight * scale);
        }
    }


    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // 焦点在按钮上时空格由按钮处理，不会到这里
        if (!CanOperate)
        {
            return;
        }
        switch (e.Key)
        {
            case VirtualKey.Space:
                TogglePlay();
                break;
            case VirtualKey.I:
                Timeline.SetStart(Timeline.Position);
                break;
            case VirtualKey.O:
                Timeline.SetEnd(Timeline.Position);
                break;
            default:
                return;
        }
        e.Handled = true;
    }


    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        if (!IsSaving && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }


    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        try
        {
            IReadOnlyList<IStorageItem> items = await e.DataView.GetStorageItemsAsync();
            ClearToasts();
            if (items.FirstOrDefault(x => ScreenshotHelper.IsRecording(x.Path)) is IStorageItem item)
            {
                await OpenAsync(item.Path);
            }
            else
            {
                Toast.Warning(Lang.VideoTrimWindow_CannotOpen, Lang.VideoTrimWindow_UnsupportedFile);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Drop video to trim");
        }
    }


    private async void Button_SelectVideo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await FileDialogHelper.PickSingleFileAsync(RootGrid.XamlRoot, ("MP4", ".mp4")) is string path)
            {
                ClearToasts();
                await OpenAsync(path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Select video to trim");
        }
    }


    /// <summary>开始新的操作时，之前的提示就过时了。</summary>
    private void ClearToasts() => StackPanel_InAppToast.Children.Clear();


    #endregion


    #region Open


    /// <summary>打开视频。失败时在窗口里提示，不抛出异常。</summary>
    /// <param name="filePath">MP4 文件。</param>
    public async Task OpenAsync(string filePath)
    {
        // 选文件的对话框、保存过程都可能在窗口关闭之后才返回
        if (_closed || IsSaving)
        {
            return;
        }
        CloseVideo();
        CancellationToken cancellationToken = _openCancellation.Token;
        IsLoading = true;
        try
        {
            Mp4File file = await VideoTrimService.OpenAsync(filePath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _file = file;
            _filePath = filePath;
            TitleText = Path.GetFileName(filePath);
            TimeSpan frameDuration = file.Duration / file.Video.Samples.Count;
            Timeline.SetVideo(file.Duration, file.KeyFrames, frameDuration);
            double interval = file.KeyFrames.Count > 1 ? (file.KeyFrames[^1] - file.KeyFrames[0]).TotalSeconds / (file.KeyFrames.Count - 1) : file.Duration.TotalSeconds;
            KeyFrameHint = string.Format(Lang.VideoTrimWindow_KeyFrameHint, interval.ToString("0.#"));
            UpdateTexts();
            IsLoading = false;
            CanEdit = true;
            Timeline.Focus(FocusState.Programmatic);
            LoadThumbnails(filePath, file.Duration, cancellationToken);
            await OpenPlayerAsync(filePath, cancellationToken);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Open video to trim: {File}", filePath);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            CloseVideo();
            Toast.Error(Lang.VideoTrimWindow_CannotOpen, ex is InvalidDataException or NotSupportedException ? Lang.VideoTrimWindow_UnsupportedFile : ex.Message);
        }
    }


    /// <summary>关闭当前视频，回到空白状态。</summary>
    private void CloseVideo()
    {
        _openCancellation.Cancel();
        _openCancellation = new CancellationTokenSource();
        ClosePlayer();
        _file = null;
        _filePath = null;
        PreviewFailed = false;
        CanEdit = false;
        IsLoading = false;
        TitleText = Lang.VideoTrimWindow_Title;
        Timeline.Clear();
        UpdateTexts();
    }


    /// <summary>在后台取时间轴的缩略图。取不到不影响剪辑。</summary>
    private async void LoadThumbnails(string filePath, TimeSpan duration, CancellationToken cancellationToken)
    {
        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
            MediaClip clip = await MediaClip.CreateFromFileAsync(file);
            var composition = new MediaComposition();
            composition.Clips.Add(clip);
            // 分段式 MP4 里系统认为的时长可能偏短，超出的部分会报错
            TimeSpan length = clip.OriginalDuration < duration ? clip.OriginalDuration : duration;
            const int count = VideoTrimTimeline.ThumbnailCount;
            List<TimeSpan> times = [.. Enumerable.Range(0, count).Select(i => length * ((i + 0.5) / count))];
            IReadOnlyList<ImageStream> streams = await composition.GetThumbnailsAsync(times, 0, 112, VideoFramePrecision.NearestKeyFrame).AsTask(cancellationToken);
            var images = new List<ImageSource>();
            foreach (ImageStream stream in streams)
            {
                using (stream)
                {
                    var image = new BitmapImage();
                    await image.SetSourceAsync(stream);
                    images.Add(image);
                }
            }
            if (!cancellationToken.IsCancellationRequested)
            {
                Timeline.SetThumbnails(images);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Load timeline thumbnails: {File}", filePath);
        }
    }


    #endregion


    #region Player


    private async Task OpenPlayerAsync(string filePath, CancellationToken cancellationToken)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
        (_, DeviceInformation? audioDevice) = await MediaAudioOutputHelper.SelectRenderDeviceAsync();
        cancellationToken.ThrowIfCancellationRequested();
        ClosePlayer();
        _audioDeviceId = audioDevice?.Id ?? MediaAudioOutputHelper.GetDefaultRenderDeviceId();
        _forceMute = audioDevice is not null;
        _player = new MediaPlayer { AutoPlay = false, IsMuted = _isMuted || _forceMute };
        // 不出现在系统媒体控制里
        _player.CommandManager.IsEnabled = false;
        if (audioDevice is not null)
        {
            _player.AudioDevice = audioDevice;
        }
        _player.MediaOpened += Player_MediaOpened;
        _player.MediaFailed += Player_MediaFailed;
        _player.PlaybackSession.PlaybackStateChanged += PlaybackSession_PlaybackStateChanged;
        _player.PlaybackSession.SeekCompleted += PlaybackSession_SeekCompleted;
        _mediaSource = MediaSource.CreateFromStorageFile(file);
        _player.Source = _mediaSource;
        MediaPlayerElement_Preview.SetMediaPlayer(_player);
    }


    /// <summary>关闭播放器并释放对文件的占用。</summary>
    private void ClosePlayer()
    {
        _positionTimer.Stop();
        _pendingSeek = null;
        _seekTime = 0;
        PlayPauseGlyph = GlyphPlay;
        if (_player is null)
        {
            return;
        }
        MediaPlayerElement_Preview.SetMediaPlayer(null);
        _player.MediaOpened -= Player_MediaOpened;
        _player.MediaFailed -= Player_MediaFailed;
        _player.PlaybackSession.PlaybackStateChanged -= PlaybackSession_PlaybackStateChanged;
        _player.PlaybackSession.SeekCompleted -= PlaybackSession_SeekCompleted;
        _player.Source = null;
        _mediaSource?.Dispose();
        _mediaSource = null;
        _player.Dispose();
        _player = null;
    }


    /// <summary>打开完成前的跳转会被忽略，这时手柄可能已经移动过，补上一次。</summary>
    private void Player_MediaOpened(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (sender == _player)
            {
                _seekTime = 0;
                Seek(Timeline.Position);
            }
        });
    }


    private void Player_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        Exception? error = args.ExtendedErrorCode;
        _logger.LogWarning(error, "Preview video to trim failed: {Error} {Message}", args.Error, args.ErrorMessage);
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (sender != _player || _filePath is null)
            {
                return;
            }
            // 音频设备用不了时整个视频都放不出来，换一个设备再试；MarkBroken 只对新设备返回 true，不会反复重试
            if (MediaAudioOutputHelper.IsAudioOutputError(error) && MediaAudioOutputHelper.MarkBroken(_audioDeviceId))
            {
                try
                {
                    await OpenPlayerAsync(_filePath, _openCancellation.Token);
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Reopen video with another audio device");
                }
            }
            ClosePlayer();
            PreviewFailed = CanEdit;
        });
    }


    private void PlaybackSession_PlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        MediaPlaybackState state = sender.PlaybackState;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (sender != _player?.PlaybackSession)
            {
                return;
            }
            bool playing = state is MediaPlaybackState.Playing;
            PlayPauseGlyph = playing ? GlyphPause : GlyphPlay;
            if (playing)
            {
                _positionTimer.Start();
            }
            else if (state is MediaPlaybackState.Paused)
            {
                _positionTimer.Stop();
            }
        });
    }


    private void TogglePlay()
    {
        if (_player is null)
        {
            return;
        }
        if (_player.PlaybackSession.PlaybackState is MediaPlaybackState.Playing)
        {
            _player.Pause();
            return;
        }
        // 只播放保留的部分
        if (Timeline.Position < Timeline.Start || Timeline.Position >= Timeline.End - TimeSpan.FromMilliseconds(100))
        {
            Seek(Timeline.Start);
        }
        _player.Play();
    }


    private void OnPositionTick()
    {
        if (_player is null || IsSeeking)
        {
            return;
        }
        TimeSpan position = _player.PlaybackSession.Position;
        if (position >= Timeline.End || position >= _player.PlaybackSession.NaturalDuration)
        {
            _player.Pause();
            Seek(Timeline.Start);
            return;
        }
        Timeline.Position = position;
        UpdatePositionText();
    }


    /// <summary>上一次跳转的时刻，为 0 时没有正在进行的跳转。</summary>
    private long _seekTime;

    /// <summary>跳转期间又要求跳到别处，等这一次完成后再跳，否则拖动时画面会一直跟不上。</summary>
    private TimeSpan? _pendingSeek;

    // 目标与当前位置相同时系统不会通知完成，超时后视为已完成
    private bool IsSeeking => _seekTime != 0 && Environment.TickCount64 - _seekTime < 500;


    private void Seek(TimeSpan position)
    {
        if (Timeline.Position != position)
        {
            Timeline.Position = position;
        }
        UpdatePositionText();
        if (_player is null)
        {
            return;
        }
        if (IsSeeking)
        {
            _pendingSeek = position;
            return;
        }
        _pendingSeek = null;
        _seekTime = Environment.TickCount64;
        _player.PlaybackSession.Position = position;
    }


    private void PlaybackSession_SeekCompleted(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (sender != _player?.PlaybackSession)
            {
                return;
            }
            _seekTime = 0;
            if (_pendingSeek is TimeSpan position)
            {
                Seek(position);
            }
        });
    }


    private void Button_PlayPause_Click(object sender, RoutedEventArgs e) => TogglePlay();

    private void MediaPlayerElement_Preview_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (CanPlay)
        {
            TogglePlay();
        }
    }


    private void Button_Mute_Click(object sender, RoutedEventArgs e)
    {
        _isMuted = !_isMuted;
        MuteGlyph = _isMuted ? GlyphMute : GlyphVolume;
        _player?.IsMuted = _isMuted || _forceMute;
    }


    #endregion


    #region Timeline


    private void Timeline_StartChanged(object? sender, EventArgs e)
    {
        _player?.Pause();
        Seek(Timeline.Start);
        UpdateTexts();
    }


    private void Timeline_EndChanged(object? sender, EventArgs e)
    {
        _player?.Pause();
        // 显示会保留的最后一帧，而不是截掉的第一帧
        TimeSpan last = Timeline.End - TimeSpan.FromMilliseconds(20);
        Seek(last > Timeline.Start ? last : Timeline.Start);
        UpdateTexts();
    }


    private void Timeline_PositionChanged(object? sender, EventArgs e)
    {
        Seek(Timeline.Position);
    }


    private void Button_SetStart_Click(object sender, RoutedEventArgs e) => Timeline.SetStart(Timeline.Position);

    private void Button_SetEnd_Click(object sender, RoutedEventArgs e) => Timeline.SetEnd(Timeline.Position);


    private void UpdateTexts()
    {
        StartText = FormatTime(Timeline.Start);
        EndText = FormatTime(Timeline.End);
        if (_file is not null)
        {
            string size = InstalledGameItem.FormatSize(Mp4Trimmer.GetDataSize(_file, Timeline.Start, Timeline.End));
            SelectionText = string.Format(Lang.VideoTrimWindow_Selection, FormatTime(Timeline.End - Timeline.Start), size);
        }
        else
        {
            SelectionText = "";
        }
        UpdatePositionText();
        OnPropertyChanged(nameof(CanSave));
    }


    private void UpdatePositionText()
    {
        PositionText = $"{FormatTime(Timeline.Position)} / {FormatTime(_file?.Duration ?? TimeSpan.Zero)}";
    }


    /// <summary>四舍五入到 0.1 秒；直接截断时，开头、结尾和保留时长会对不上。</summary>
    private static string FormatTime(TimeSpan time)
    {
        time = TimeSpan.FromMilliseconds(Math.Round(time.TotalMilliseconds / 100) * 100);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss\\.f}" : $"{time:mm\\:ss\\.f}";
    }


    #endregion


    #region Save


    private async void Button_SaveAs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_filePath is not string source)
            {
                return;
            }
            _player?.Pause();
            // 保留原名里的时间，截图页据此排在原录像旁边
            string name = $"{Path.GetFileNameWithoutExtension(source)}_trim";
            if (await FileDialogHelper.OpenSaveFileDialogAsync(RootGrid.XamlRoot, name, ("MP4", ".mp4")) is string target && source == _filePath)
            {
                await SaveAsync(target);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Select where to save trimmed video");
        }
    }


    private async void Button_Overwrite_Click(object sender, RoutedEventArgs e)
    {
        Flyout_Overwrite.Hide();
        if (_filePath is not null)
        {
            await SaveAsync(_filePath);
        }
    }


    private void Button_CancelSave_Click(object sender, RoutedEventArgs e) => _saveCancellation?.Cancel();


    /// <summary>保存选中的一段。失败时在窗口里提示，不抛出异常。</summary>
    /// <param name="target">保存位置，可以就是原视频。</param>
    private async Task SaveAsync(string target)
    {
        if (_closed || !CanSave || _file is not Mp4File file || _filePath is not string source)
        {
            return;
        }
        bool overwrite = VideoTrimService.IsSamePath(source, target);
        TimeSpan start = Timeline.Start, end = Timeline.End;
        _player?.Pause();
        ClearToasts();
        _saveCancellation = new CancellationTokenSource();
        SaveProgress = 0;
        IsSaving = true;
        bool saved = false;
        try
        {
            var progress = new Progress<double>(x => SaveProgress = x);
            await VideoTrimService.SaveAsync(source, file, start, end, target, ClosePlayer, progress, _saveCancellation.Token);
            saved = true;
            _logger.LogInformation("Trimmed video {Source} from {Start} to {End}, saved to {Target}", source, start, end, target);
            WeakReferenceMessenger.Default.Send(new ScreenRecordSavedMessage(target));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Trim video {Source} to {Target}", source, target);
            if (!_closed)
            {
                Toast.Error(Lang.VideoTrimWindow_SaveFailed, ex.Message, 0);
            }
        }
        finally
        {
            IsSaving = false;
            _saveCancellation.Dispose();
            _saveCancellation = null;
        }
        if (!saved && !overwrite)
        {
            DeleteEmptyFile(target);
        }
        if (_closed)
        {
            return;
        }
        if (saved)
        {
            Toast.ShowWithButton(InfoBarSeverity.Success, Lang.VideoTrimWindow_Saved, Path.GetFileName(target), Lang.ScreenshotPage_OpenFolder, () => ScreenRecordService.OpenInFolder(target), null, 8000);
        }
        if (saved && overwrite)
        {
            await OpenAsync(source);
        }
        else if (_player is null && !PreviewFailed)
        {
            // 覆盖失败，但播放器已经为此关闭；只重开播放器，选好的范围还在
            try
            {
                await OpenPlayerAsync(source, _openCancellation.Token);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Reopen preview: {File}", source);
                PreviewFailed = CanEdit;
            }
        }
    }


    /// <summary>系统的保存对话框会先建好空文件，没有保存成功时删掉。</summary>
    private void DeleteEmptyFile(string filePath)
    {
        try
        {
            if (new FileInfo(filePath) is { Exists: true, Length: 0 })
            {
                File.Delete(filePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Delete empty file {File}", filePath);
        }
    }


    #endregion

}
