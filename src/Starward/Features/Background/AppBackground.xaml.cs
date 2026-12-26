using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.Codec;
using Starward.Features.CustomGame;
using Starward.Codec.ICC;
using Starward.Features.ViewHost;
using Starward.Helpers;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using WinRT;
using DeviceInformation = Windows.Devices.Enumeration.DeviceInformation;


namespace Starward.Features.Background;

[INotifyPropertyChanged]
public sealed partial class AppBackground : UserControl
{
    /// <summary>
    /// 当前 AppBackground 实例（全局单例访问点）。
    /// </summary>
    public static AppBackground Current { get; private set; }


    private readonly ILogger<AppBackground> _logger = AppConfig.GetLogger<AppBackground>();

    private readonly BackgroundService _backgroundService = AppConfig.GetService<BackgroundService>();

    private readonly FavorWallpaperService _favorWallpaperService = AppConfig.GetService<FavorWallpaperService>();

    private readonly VideoTranscodeService _videoTranscodeService = AppConfig.GetService<VideoTranscodeService>();


    public AppBackground()
    {
        Current = this;
        this.InitializeComponent();
        // 通过 Messenger 监听背景变更、主窗口状态变化、视频音量变化
        WeakReferenceMessenger.Default.Register<BackgroundChangedMessage>(this, OnBackgroundChanged);
        WeakReferenceMessenger.Default.Register<MainWindowStateChangedMessage>(this, OnMainWindowStateChanged);
        WeakReferenceMessenger.Default.Register<VideoBgVolumeChangedMessage>(this, OnVideoBgVolumeChanged);
        WeakReferenceMessenger.Default.Register<RemovableStorageDeviceChangedMessage>(this, OnRemovableStorageDeviceChanged);
        this.Loaded += AppBackground_Loaded;
        this.Unloaded += AppBackground_Unloaded;
    }


    private void AppBackground_Loaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        this.XamlRoot.Changed -= XamlRoot_Changed;
        this.XamlRoot.Changed += XamlRoot_Changed;
        MediaDevice.DefaultAudioRenderDeviceChanged -= MediaDevice_DefaultAudioRenderDeviceChanged;
        MediaDevice.DefaultAudioRenderDeviceChanged += MediaDevice_DefaultAudioRenderDeviceChanged;
    }


    private void AppBackground_Unloaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        // 控件卸载时必须释放视频资源，否则 MediaPlayer 和 Win2D 资源会泄漏
        DisposeVideoResource();
        StopFolderTimerOnUnloaded();
        this.XamlRoot?.Changed -= XamlRoot_Changed;
        // 静态事件会一直拿着本实例，必须退订
        MediaDevice.DefaultAudioRenderDeviceChanged -= MediaDevice_DefaultAudioRenderDeviceChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
    }

    /// <summary>
    /// XamlRoot 变化（例如 DPI 缩放改变、窗口移动到不同显示器）时重新加载背景，以匹配新分辨率。
    /// </summary>
    private void XamlRoot_Changed(Microsoft.UI.Xaml.XamlRoot sender, Microsoft.UI.Xaml.XamlRootChangedEventArgs args)
    {
        if (_lastScale != sender.RasterizationScale)
        {
            _ = UpdateBackgroundAsync();
        }
    }



    /// <summary>
    /// 当前关联的游戏 ID。设置时会触发背景初始化或更新。
    /// </summary>
    public GameId CurrentGameId
    {
        get; set
        {
            // 随机模式：切换游戏（含启动后首次赋值）时换一张。必须在 InitializeBackgroundImage 之前：
            // 它直接读 bg_ / custom_bg_ 贴出第一帧，随机结果晚一步就会先闪一下上次的壁纸。
            // 只在 GameBiz 真的变了时随机，崩坏3 国际服换区服等同 biz 内的重新赋值不算「切换游戏」。
            if (value is not null && field?.GameBiz != value.GameBiz)
            {
                _favorWallpaperService.TryShuffleWallpaper(value.GameBiz);
                _refreshBackground = true;
                CancelPickingFolderFile();
            }
            if (field is null)
            {
                field = value;
                InitializeBackgroundImage();
            }
            field = value;
            _ = UpdateBackgroundAsync();
        }
    }


    public ImageSource? PlacehoderImageSource { get; set => SetProperty(ref field, value); }

    public ImageSource? BackgroundImageSource
    {
        get; set
        {
            if (value is null && field is not null)
            {
                PlacehoderImageSource = field;
            }
            SetProperty(ref field, value);
        }
    }

    public bool IsUpdateBackgroundRunning { get; set => SetProperty(ref field, value); }

    public GameBackground? CurrentGameBackground { get; private set; }

    /// <summary>上一次成功显示的背景文件路径，用于避免重复加载。</summary>
    private string? _lastBackgroundFile;

    private double _lastScale = 1;

    /// <summary>
    /// 刚切换到当前游戏（含软件启动），还没从背景文件夹里换过一张。只对用了背景文件夹的自定义游戏有用，每次切换只换一次。
    /// </summary>
    private bool _refreshBackground;

    /// <summary>
    /// 主窗口不在眼前时插拔过存储设备，等窗口激活再检查背景文件夹。
    /// </summary>
    private bool _checkFolderBackgroundOnActivate;

    /// <summary>标记是否因为缺少 VP9 扩展而触发过失败提示。</summary>
    private bool _needToInstallVp9VideoExtension;

    /// <summary>
    /// 解不了、没能播放的视频背景文件（转码前的原始路径），期间显示默认背景图。
    /// 窗口激活时的兜底重启要跳过它，否则每次激活都会重试、重弹提示。
    /// </summary>
    private string? _undecodableVideoFile;

    /// <summary>
    /// <see cref="_undecodableVideoFile"/> 是否因系统缺 HEVC 解码器而在播放前被拦下。只有这种情况在装好扩展后自动重试；
    /// 播放时才发现视频轨解不了的，重试也还是失败，不自动重试。
    /// </summary>
    private bool _undecodableVideoMissingHevcDecoder;


    /// <summary>
    /// 初始化背景图片（首次设置 CurrentGameId 时调用）。
    /// 仅处理非视频的缓存背景；视频背景延迟到 UpdateBackgroundAsync 处理。
    /// </summary>
    private void InitializeBackgroundImage()
    {
        try
        {
            // 背景文件夹可能在休眠的硬盘或断开的网络盘上，不能在这里同步读；要随机换的那张也还没选出来。同视频一样先留空
            bool isFolder = BackgroundService.IsFolderBackground(CurrentGameId);
            var file = isFolder ? null : BackgroundService.GetCachedBackgroundFile(CurrentGameId);
            if (isFolder || file != null)
            {
                if (file != null && !BackgroundService.FileIsSupportedVideo(file))
                {
                    BackgroundImageSource = new BitmapImage(new Uri(file));
                }
                try
                {
                    string? hex = AppConfig.AccentColor;
                    if (!string.IsNullOrWhiteSpace(hex))
                    {
                        Color color = ColorHelper.ToColor(hex);
                        AccentColorHelper.ChangeAppAccentColor(color);
                    }
                }
                catch { }
            }
            else
            {
                BackgroundImageSource = new BitmapImage(new Uri("ms-appx:///Assets/Image/UI_CutScene_1130320101A.png"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize background image");
        }

    }



    /// <summary>用于取消正在进行的背景更新任务。</summary>
    private CancellationTokenSource? updateBackgroundCts;


    /// <summary>
    /// 更新当前游戏的背景（图片或视频）。
    /// 支持传入指定 background 用于外部直接指定；内部实现两轮尝试（快速超时 + 完整下载）。
    /// </summary>
    /// <param name="background">可选的指定背景。传入时优先使用，否则通过 BackgroundService 获取推荐背景。</param>
    public async Task UpdateBackgroundAsync(GameBackground? background = null)
    {
        string? imageFilePath = null;
        string? previousFile = _lastBackgroundFile;
        CancellationTokenSource? updateCts = null;
        try
        {
            IsUpdateBackgroundRunning = true;

            updateBackgroundCts?.Cancel();
            updateCts = new();
            updateBackgroundCts = updateCts;
            CancellationToken cancellationToken = updateCts.Token;

            if (CurrentGameId is null)
            {
                DisposeVideoResource();
                BackgroundImageSource = new BitmapImage(new Uri("ms-appx:///Assets/Image/UI_CutScene_1130320101A.png"));
                CurrentGameBackground = null;
                WeakReferenceMessenger.Default.Send(new BackgroundDisplayedMessage(null));
                return;
            }

            // 本次从背景文件夹里选出的文件，两轮用同一张
            string? folderFile = null;
            // 两轮策略：第一轮对网络请求设置短超时（快速回退），第二轮允许完整等待
            for (int i = 0; i < 2; i++)
            {
                bool apiCancelled = false;
                string? filePath = null;
                // 记入设置的背景文件名，取自本区服的链接或自定义背景设置。filePath 可能是其他区服下载的同内容文件（见 BackgroundService.ResolveBackgroundFile），
                // 不能拿它的文件名记录：GetSuggestedGameBackgroundAsync 靠这个名字在背景列表里认出上次用的是哪一张。
                string? bgName = null;
                GameBackground? gameBackground = null;
                try
                {
                    bool timeout = i == 0 && background is null;
                    CancellationToken apiCancellationToken = timeout ? new CancellationTokenSource(1000).Token : CancellationToken.None;
                    CancellationToken downloadCancellationToken = timeout ? new CancellationTokenSource(3000).Token : CancellationToken.None;
                    gameBackground = background ?? await _backgroundService.GetSuggestedGameBackgroundAsync(CurrentGameId, apiCancellationToken);
                    if (gameBackground is null)
                    {
                        filePath = BackgroundService.GetFallbackBackgroundImage(CurrentGameId);
                    }
                    else if (gameBackground.Type is GameBackground.BACKGROUND_TYPE_CUSTOM)
                    {
                        bgName = Path.GetFileName(gameBackground.Background.Url);
                        filePath = BackgroundService.ResolveBackgroundFile(gameBackground.Background.Url) ?? gameBackground.Background.Url;
                    }
                    else if (gameBackground.Type is GameBackground.BACKGROUND_TYPE_FOLDER)
                    {
                        BackgroundFolder.TryParseRecord(AppConfig.GetBg(CurrentGameId.GameBiz), out string? lastName);
                        if (folderFile is null)
                        {
                            using CancellationTokenSource folderCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, downloadCancellationToken);
                            try
                            {
                                // 硬盘休眠或网络盘断开时读目录会卡住且打断不了，WaitAsync 只是不再等它：第一轮先显示默认图，第二轮再慢慢等
                                folderFile = await _backgroundService.GetFolderBackgroundFileAsync(gameBackground.Background.Url, lastName, _refreshBackground, folderCts.Token)
                                                                     .WaitAsync(folderCts.Token);
                            }
                            catch (OperationCanceledException) { }
                            if (cancellationToken.IsCancellationRequested)
                            {
                                return;
                            }
                            if (folderFile is not null)
                            {
                                // 选出来就记下，不等显示完：中途被新一轮更新取代（如窗口换了显示器）时，接着用这一张，不会连换两次
                                AppConfig.SetBg(CurrentGameId.GameBiz, BackgroundFolder.ToRecord(Path.GetFileName(folderFile)));
                                _refreshBackground = false;
                            }
                        }
                        // 文件夹用不了时保留原来的记录，恢复后还显示那一张
                        bgName = BackgroundFolder.ToRecord(folderFile is null ? lastName : Path.GetFileName(folderFile));
                        filePath = folderFile ?? BackgroundService.GetDefaultBackgroundImage();
                    }
                    else if (gameBackground.Type is GameBackground.BACKGROUND_TYPE_VIDEO && !gameBackground.StopVideo)
                    {
                        bgName = Path.GetFileName(gameBackground.Video.Url);
                        filePath = await _backgroundService.GetBackgroundFileAsync(gameBackground.Video.Url, downloadCancellationToken);
                        if (!string.IsNullOrWhiteSpace(gameBackground.Background?.Url) && IsVP9VideoExtensionRequiredButMissing(filePath))
                        {
                            // 官方扩展能播、只是没装：不再退回 libvpx 软解，而是像用户手动暂停一样显示该视频的静态图并提示安装。
                            // 暂停状态随后照常被记住（SetStopOfficialVideo），装好扩展后要用户点播放才会重新检查并播放。
                            gameBackground.StopVideo = true;
                            ShowVP9ExtensionRequiredToast();
                            bgName = Path.GetFileName(gameBackground.Background.Url);
                            filePath = await _backgroundService.GetBackgroundFileAsync(gameBackground.Background.Url, downloadCancellationToken);
                        }
                    }
                    else
                    {
                        bgName = Path.GetFileName(gameBackground.Background.Url);
                        filePath = await _backgroundService.GetBackgroundFileAsync(gameBackground.Background.Url, downloadCancellationToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    apiCancelled = true;
                    // 回落显示的是设置里记的背景，名字保持不变（它的文件也可能换成了同内容文件）
                    bgName = AppConfig.GetBg(CurrentGameId.GameBiz);
                    filePath = BackgroundService.GetFallbackBackgroundImage(CurrentGameId);
                }
                catch (Exception ex)
                {
                    bgName = AppConfig.GetBg(CurrentGameId.GameBiz);
                    filePath = BackgroundService.GetFallbackBackgroundImage(CurrentGameId);
                    _logger.LogError(ex, "Update background image");
                }
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                if (filePath == _lastBackgroundFile)
                {
                    if (BackgroundService.FileIsSupportedVideo(filePath))
                    {
                        if (!CanRetryUndecodableVideo(filePath))
                        {
                            continue;
                        }
                    }
                    else if (_lastScale == this.XamlRoot.GetUIScaleFactor())
                    {
                        continue;
                    }
                }
                // 切走之前先把当前视频画面拍成一张独立快照当占位图。
                // 视频背景重建要读盘、起解码器、等首帧，比静态图慢一个数量级，这期间 ImageEx 的主图
                // Opacity 是 0，全靠占位图撑着；而占位图默认接手的是刚被弃用的 CanvasImageSource，
                // 它的表面内容在窗口隐藏 / 停止绘制之后未必还在——表现就是从托盘恢复并随机换壁纸时闪一下。
                // 占位图优先 CPU 位图：CanvasImageSource 在窗口隐藏后像素不可靠。
                ImageSource? videoPlaceholder = TryCreateFrozenVideoBitmap() ?? (ImageSource?)TryCaptureVideoFrameSnapshot();
                DisposeVideoResource();
                BackgroundImageSource = null;
                if (videoPlaceholder is not null)
                {
                    // 必须在 BackgroundImageSource 置空之后：那个 setter 会把旧图源塞进占位图，晚一步就被它覆盖。
                    PlacehoderImageSource = videoPlaceholder;
                }
                if (filePath != null)
                {
                    if (gameBackground?.Type is GameBackground.BACKGROUND_TYPE_VIDEO)
                    {
                        await SetVideoBackgroundAsync(gameBackground, filePath, cancellationToken);
                    }
                    else if (BackgroundService.FileIsSupportedVideo(filePath))
                    {
                        await StartMediaPlayerAsync(filePath, cancellationToken);
                    }
                    else
                    {
                        imageFilePath = filePath;
                        await ChangeBackgroundImageAsync(filePath, cancellationToken);
                    }
                    _lastBackgroundFile = filePath;
                    _lastScale = this.XamlRoot.GetUIScaleFactor();
                    CurrentGameBackground = gameBackground;
                    if (!apiCancelled && gameBackground is not null)
                    {
                        // 记录最后使用的背景（包括自定义背景），用于下次启动、切换游戏或移动显示器时恢复。
                        AppConfig.SetBg(CurrentGameId.GameBiz, bgName ?? Path.GetFileName(filePath));
                        // 记录上次是否使用官方版本海报：背景列表更新后据此恢复海报（见 GetSuggestedGameBackgroundAsync）。
                        AppConfig.SetUseVersionPoster(CurrentGameId.GameBiz, gameBackground.Type is GameBackground.BACKGROUND_TYPE_POSTER);
                        // 官方视频：记忆播放/暂停，列表更新后仍按偏好恢复（见 GetSuggestedGameBackgroundAsync）。
                        if (gameBackground.Type is GameBackground.BACKGROUND_TYPE_VIDEO)
                        {
                            AppConfig.SetStopOfficialVideo(CurrentGameId.GameBiz, gameBackground.StopVideo);
                        }
                        if (gameBackground.Type is not (GameBackground.BACKGROUND_TYPE_CUSTOM or GameBackground.BACKGROUND_TYPE_FOLDER))
                        {
                            var list = await _backgroundService.GetGameBackgroundsAsync(CurrentGameId);
                            AppConfig.SetGameBackgroundIds(CurrentGameId.GameBiz, string.Join(',', list.Select(x => x.Id)));
                        }
                    }
                }
            }
            if (!cancellationToken.IsCancellationRequested)
            {
                _refreshBackground = false;
            }
            // 通知启动器页面当前实际显示的背景，使播放/暂停按钮状态与之保持一致。
            WeakReferenceMessenger.Default.Send(new BackgroundDisplayedMessage(CurrentGameBackground));
        }
        catch (OperationCanceledException) { }
        catch (COMException ex) when (ex.HResult == -2003292277)
        {
            // 0x88982F8B：WebP 解码失败（常见于未安装 WebP 图像扩展）
            if (Path.GetExtension(imageFilePath)?.Equals(".webp", StringComparison.OrdinalIgnoreCase) ?? false)
            {
                InAppToast.MainWindow?.ShowWithButton(InfoBarSeverity.Warning,
                                                      Lang.AppBackground_ImageDecodingFailed,
                                                      Lang.AppBackground_PleaseInstallTheWebPImageExtension,
                                                      Lang.Common_Download,
                                                      async () => await Launcher.LaunchUriAsync(new("https://apps.microsoft.com/detail/9pg2dk419drg")));
            }
            else
            {
                InAppToast.MainWindow?.Warning(Lang.AppBackground_ImageDecodingFailed);
            }
            _logger.LogError(ex, "Cannot decode image: '{path}'", imageFilePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Update background image");
        }
        finally
        {
            // 只有最新一轮才能收起「正在更新」：被取代的旧一轮可能晚于新一轮结束，若它也置 false，
            // 新一轮还没播上时窗口激活的兜底分支就会误判背景空闲，把过期的视频重新拉起。
            if (updateCts is null || ReferenceEquals(updateBackgroundCts, updateCts))
            {
                IsUpdateBackgroundRunning = false;
                UpdateFolderTimer(restart: _lastBackgroundFile != previousFile);
            }
        }
    }


    /// <summary>
    /// 加载并显示静态背景图片，同时提取强调色。
    /// 根据窗口大小决定是否缩放解码，避免内存浪费。
    /// </summary>
    /// <param name="file">图片文件完整路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private async Task ChangeBackgroundImageAsync(string file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var fs = File.OpenRead(file);
        var decoder = await BitmapDecoder.CreateAsync(fs.AsRandomAccessStream());

        double scale = this.XamlRoot.GetUIScaleFactor();
        int decodeWidth = 0, decodeHeight = 0;
        double windowWidth = ActualWidth * scale, windowHeight = ActualHeight * scale;

        if (decoder.PixelWidth <= windowWidth || decoder.PixelHeight <= windowHeight)
        {
            // 原图小于等于窗口尺寸，直接加载
            decodeWidth = (int)decoder.PixelWidth;
            decodeHeight = (int)decoder.PixelHeight;
            var writeableBitmap = new WriteableBitmap(decodeWidth, decodeHeight);
            fs.Position = 0;
            await writeableBitmap.SetSourceAsync(fs.AsRandomAccessStream());
            cancellationToken.ThrowIfCancellationRequested();
            Color? color = AccentColorHelper.GetAccentColor(writeableBitmap.PixelBuffer, decodeWidth, decodeHeight);
            AccentColorHelper.ChangeAppAccentColor(color);
            AppConfig.AccentColor = color?.ToHex() ?? null;
            BackgroundImageSource = writeableBitmap;
        }
        else
        {
            // 按窗口比例缩放解码（使用 Fant 插值）
            if (windowWidth * decoder.PixelHeight > windowHeight * decoder.PixelWidth)
            {
                decodeWidth = (int)windowWidth;
                decodeHeight = (int)(windowWidth * decoder.PixelHeight / decoder.PixelWidth);
            }
            else
            {
                decodeHeight = (int)windowHeight;
                decodeWidth = (int)(windowHeight * decoder.PixelWidth / decoder.PixelHeight);
            }
            using var soft = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                                                                  BitmapAlphaMode.Premultiplied,
                                                                  new BitmapTransform
                                                                  {
                                                                      ScaledWidth = (uint)decodeWidth,
                                                                      ScaledHeight = (uint)decodeHeight,
                                                                      InterpolationMode = BitmapInterpolationMode.Fant
                                                                  },
                                                                  ExifOrientationMode.IgnoreExifOrientation,
                                                                  ColorManagementMode.DoNotColorManage);
            var softwareBitmapSource = new SoftwareBitmapSource();
            await softwareBitmapSource.SetBitmapAsync(soft);

            cancellationToken.ThrowIfCancellationRequested();

            // 从 SoftwareBitmap 直接读取原始像素用于提取强调色（避免二次拷贝）
            using BitmapBuffer bitmapBuffer = soft.LockBuffer(BitmapBufferAccessMode.Read);
            using IMemoryBufferReference memoryBufferReference = bitmapBuffer.CreateReference();
            memoryBufferReference.As<AccentColorHelper.IMemoryBufferByteAccess>().GetBuffer(out nint bufferPtr, out uint capacity);
            Color? color = AccentColorHelper.GetAccentColor(bufferPtr, capacity, decodeWidth, decodeHeight);
            AccentColorHelper.ChangeAppAccentColor(color);
            AppConfig.AccentColor = color?.ToHex() ?? null;
            BackgroundImageSource = softwareBitmapSource;
        }
    }



    #region Background Folder


    /// <summary>
    /// 换一张时最多等文件夹多久。硬盘休眠时要等几秒，断开的网络盘可能一直没有回应。
    /// </summary>
    private static readonly TimeSpan PickFolderFileTimeout = TimeSpan.FromSeconds(30);

    /// <summary>背景文件夹的自动更换计时器，没开启过时为 null。</summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _folderTimer;

    /// <summary>控件已卸载，不能再启动计时器：运行中的计时器会一直拿着本实例。</summary>
    private bool _folderTimerDisabled;

    /// <summary>正在为「换一张」选文件；没有在选时为 null。</summary>
    private CancellationTokenSource? _pickFolderFileCts;


    /// <summary>
    /// 从背景文件夹里换一张。先在后台选好再换，期间保持当前画面，不会因为文件夹读得慢而闪出默认背景图。
    /// </summary>
    /// <returns>文件夹里没有别的能用的文件时返回 false；其余情况返回 true，包括上一次还没选好、等待期间切走或换了背景。</returns>
    public async Task<bool> ShowNextFolderBackgroundAsync()
    {
        if (_pickFolderFileCts is not null || !BackgroundService.IsFolderBackground(CurrentGameId))
        {
            return true;
        }
        GameBiz biz = CurrentGameId.GameBiz;
        string folder = CustomGameService.GetBackgroundFolder(biz)!;
        BackgroundFolder.TryParseRecord(AppConfig.GetBg(biz), out string? lastName);
        string? file = null;
        using CancellationTokenSource cts = new(PickFolderFileTimeout);
        _pickFolderFileCts = cts;
        try
        {
            // 读目录卡住时取消不掉，WaitAsync 只是不再等它
            file = await _backgroundService.GetFolderBackgroundFileAsync(folder, lastName, true, cts.Token).WaitAsync(cts.Token);
        }
        catch (OperationCanceledException) { }
        if (!ReferenceEquals(_pickFolderFileCts, cts))
        {
            // 已经切到别的游戏
            return true;
        }
        _pickFolderFileCts = null;
        if (CustomGameService.GetBackgroundFolder(biz) != folder)
        {
            return true;
        }
        if (file is null || file == _lastBackgroundFile)
        {
            return false;
        }
        AppConfig.SetBg(biz, BackgroundFolder.ToRecord(Path.GetFileName(file)));
        // 已经选好了，更新时显示记下的这一张，不再随机
        _refreshBackground = false;
        _ = UpdateBackgroundAsync();
        return true;
    }


    /// <summary>
    /// 不再等正在选的文件，用于切换游戏和控件卸载。
    /// </summary>
    private void CancelPickingFolderFile()
    {
        CancellationTokenSource? cts = _pickFolderFileCts;
        _pickFolderFileCts = null;
        cts?.Cancel();
    }


    /// <summary>
    /// 按当前游戏的设置启动或停止自动更换。
    /// </summary>
    /// <param name="restart">背景刚换过，重新计时；false 时间隔没变就不打断正在进行的计时。</param>
    private void UpdateFolderTimer(bool restart)
    {
        int minutes = BackgroundService.IsFolderBackground(CurrentGameId) ? AppConfig.GetBackgroundFolderInterval(CurrentGameId.GameBiz) : 0;
        if (minutes == 0 || _folderTimerDisabled)
        {
            _folderTimer?.Stop();
            return;
        }
        if (_folderTimer is null)
        {
            _folderTimer = DispatcherQueue.CreateTimer();
            _folderTimer.Tick += FolderTimer_Tick;
        }
        TimeSpan interval = TimeSpan.FromMinutes(minutes);
        if (restart || !_folderTimer.IsRunning || _folderTimer.Interval != interval)
        {
            _folderTimer.Stop();
            _folderTimer.Interval = interval;
            _folderTimer.Start();
        }
    }


    /// <summary>
    /// 到了自动更换的时间。窗口不在眼前或已熄屏时跳过这一次：换了也看不到，视频还会在后台播起来。
    /// </summary>
    private async void FolderTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        try
        {
            if (IsUpdateBackgroundRunning || !IsMainWindowShowing() || IsDisplayOff())
            {
                return;
            }
            await ShowNextFolderBackgroundAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Change folder background by timer");
        }
    }


    /// <summary>
    /// 控件卸载：停掉自动更换。还没结束的背景更新也不会再把它启动。
    /// </summary>
    private void StopFolderTimerOnUnloaded()
    {
        _folderTimerDisabled = true;
        _folderTimer?.Stop();
        CancelPickingFolderFile();
    }


    #endregion



    #region Video

    /// <summary>不超过此大小的背景视频会读入内存循环播放，避免每次循环重新读盘。</summary>
    private const long InMemoryVideoBackgroundMaxBytes = 32L * 1024 * 1024;

    /// <summary>当前正在播放视频背景的 MediaPlayer 实例（帧服务器模式）。</summary>
    private MediaPlayer? _mediaPlayer;

    /// <summary>当前视频源；内存播放时需与流一起保持存活。</summary>
    private MediaSource? _mediaSource;

    /// <summary>内存播放时持有的视频数据；MediaPlayer 释放前不可关掉。</summary>
    private InMemoryRandomAccessStream? _mediaStream;

    /// <summary>包住 <see cref="_mediaSource"/> 的播放项，用来监听视频轨打开失败。</summary>
    private MediaPlaybackItem? _mediaPlaybackItem;

    /// <summary><see cref="_mediaPlaybackItem"/> 对应的背景文件（转码前的原始路径）。</summary>
    private string? _mediaPlaybackFile;

    /// <summary>用于取消尚未完成的内存读入 / 启动，避免切换背景后旧任务再创建播放器。</summary>
    private CancellationTokenSource? _startMediaPlayerCts;

    /// <summary>用于接收视频帧的 Win2D 渲染目标。</summary>
    private CanvasRenderTarget? _videoSurface;

    /// <summary>视频背景上层叠加的主题图片（CanvasBitmap）。</summary>
    private CanvasBitmap? _videoOverlayImage;

    /// <summary>最终作为背景显示的 CanvasImageSource（每帧更新）。</summary>
    private CanvasImageSource? _videoImageSource;

    /// <summary>
    /// 窗口隐藏时把视频画面冻成 <see cref="WriteableBitmap"/> 顶上。
    /// <see cref="_videoImageSource"/> 是 SurfaceImageSource，藏窗口后合成器会丢掉像素，
    /// 恢复时若仍拿它当 Source 就会先闪一下空白。CPU 位图不受影响。
    /// </summary>
    private bool _videoDisplayFrozen;

    /// <summary>窗口再次可见并续播后，等成功画出下一帧再把 Source 切回 <see cref="_videoImageSource"/>。</summary>
    private bool _resumeVideoSurfaceOnNextFrame;

    /// <summary>用于限制同时处理视频帧的信号量，避免 Win2D 绘制冲突。</summary>
    private SemaphoreSlim _videoSemaphore = new SemaphoreSlim(1, 1);

    /// <summary>
    /// 熄屏时释放了播放器（或熄屏期间跳过了创建），等亮屏再重建。
    /// 帧服务器模式的 MediaPlayer 在线程池线程上靠等垂直同步定节拍，熄屏后没有 vblank，等待立即返回，
    /// 空转吃满一个核心；Pause 也停不下这个循环，只能释放播放器。
    /// </summary>
    private bool _videoPlayerReleasedForDisplayOff;

    /// <summary>
    /// 当前播放器所用的备用音频输出设备；null 表示跟随系统默认设备。
    /// 默认设备建不了音频流时才会换到备用设备，见 <see cref="OnVideoAudioOutputFailed"/>。
    /// </summary>
    private DeviceInformation? _videoAudioDevice;

    /// <summary>当前播放器开播时所用音频输出设备的 ID（跟随默认设备时为开播那一刻的默认设备），播放失败时据此记下坏设备。</summary>
    private string? _videoAudioDeviceId;

    /// <summary>
    /// 默认设备和全部备用设备都建不了音频流、改显示静态画面的视频背景文件（转码前的原始路径）。
    /// 窗口激活时的兜底重启要跳过它，改为检查默认设备是否恢复。
    /// </summary>
    private string? _audioUnavailableVideoFile;

    /// <summary>「音频输出设备不可用」本次运行是否提示过。主窗口关到托盘后会重建本控件，所以用静态字段。</summary>
    private static bool _videoAudioUnavailableToastShown;

    /// <summary>窗口激活时检查默认音频设备是否恢复的基础间隔。</summary>
    private static readonly TimeSpan VideoAudioRecoveryCheckInterval = TimeSpan.FromSeconds(30);

    /// <summary>检查间隔的上限：探测说恢复了、真播起来却又失败时逐次加倍到这里为止。</summary>
    private static readonly TimeSpan MaxVideoAudioRecoveryCheckInterval = TimeSpan.FromMinutes(30);

    /// <summary>当前的检查间隔；默认设备变化时重置为 <see cref="VideoAudioRecoveryCheckInterval"/>。</summary>
    private TimeSpan _videoAudioRecoveryCheckInterval = VideoAudioRecoveryCheckInterval;

    /// <summary>下次允许因窗口激活而检查的时刻（<see cref="Environment.TickCount64"/>）。</summary>
    private long _nextVideoAudioRecoveryCheck;

    /// <summary>是否正在检查默认音频设备，避免默认设备变化与窗口激活同时触发两次重建。</summary>
    private bool _videoAudioRecoveryRunning;

    /// <summary>上一次重建是否因探测到默认设备恢复而发起；之后默认设备上仍建不了流，说明探测不可信，要拉长检查间隔。</summary>
    private bool _videoAudioRecoveryRebuilt;


    /// <summary>
    /// 计算背景视频实际使用的音量（0-100）。
    /// 规则：仅当启用“自定义背景”时才使用按游戏保存的音量值，否则强制为 0（静音）。
    /// </summary>
    private int GetEffectiveVideoVolume()
    {
        if (CurrentGameId is null)
        {
            return 0;
        }
        var biz = CurrentGameId.GameBiz;
        return AppConfig.GetEnableCustomBg(biz) ? AppConfig.GetVideoBgVolume(biz) : 0;
    }


    /// <summary>「需要 VP9 扩展」提示是否还停留在界面上（用户未点关闭）。</summary>
    private bool _vp9ExtensionRequiredToastOpen;


    /// <summary>
    /// 提示此视频背景需要 VP9 视频扩展。带下载按钮的提示不会自动消失，上一条还开着时不再叠加，
    /// 否则反复点播放、或更新背景的两轮尝试会叠出多条。
    /// </summary>
    private void ShowVP9ExtensionRequiredToast()
    {
        if (_vp9ExtensionRequiredToastOpen || InAppToast.MainWindow is not { } toast)
        {
            return;
        }
        _vp9ExtensionRequiredToastOpen = true;
        toast.ShowWithButton(InfoBarSeverity.Warning,
                             null,
                             Lang.AppBackground_VideoPausedPleaseInstallTheVP9VideoExtensions,
                             Lang.Common_Download,
                             async () => await Launcher.LaunchUriAsync(new("https://apps.microsoft.com/detail/9n4d0msmp0pt")),
                             () => _vp9ExtensionRequiredToastOpen = false);
    }


    /// <summary>
    /// 视频是否属于「官方 VP9 视频扩展能播，但系统没装扩展」：webm 且为 VP8，或非 RGB 的 Profile 0 VP9。
    /// 高 Profile / RGB 的 VP9 扩展也解不了，照旧走 libvpx 软解 + 后台转码，不在此列；已经转码成 H.264 的也不在此列。
    /// </summary>
    /// <param name="file">视频文件完整路径。</param>
    /// <returns>需要提示安装扩展并改用静态图时返回 true。</returns>
    private static bool IsVP9VideoExtensionRequiredButMissing(string? file)
    {
        if (file is null || !Path.GetExtension(file).Equals(".webm", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        // 先查扩展：已安装时不必读文件头
        if (VP9Helper.IsVP9DecoderInstalled())
        {
            return false;
        }
        // 转码后原片会被删掉，读不到文件头时下面两个判断都返回 false，会被误判成「需要安装扩展」
        if (VideoTranscodeService.TryGetTranscodedFile(file, out _))
        {
            return false;
        }
        return VP9Helper.IsVP8VideoFile(file) || !VP9Helper.IsVP9HighProfileOrRGB(file);
    }


    /// <summary>
    /// 为指定的视频文件启动 MediaPlayer（使用帧服务器模式）。
    /// 文件不超过 <see cref="InMemoryVideoBackgroundMaxBytes"/> 时读入内存循环播放；更大或失败则从文件流式播放。
    /// .webm 文件会根据检测结果注册 VP9/Vorbis 本地解码器；首播高 Profile / RGB 的 VP9 会先等转码。
    /// 默认音频输出设备已知建不了流时改用备用设备（音量 0），一个都不行就显示静态画面，见 <see cref="MediaAudioOutputHelper"/>。
    /// 同一时刻只认最新一次启动：新的启动或 <see cref="DisposeVideoResource"/> 会取消仍在进行中的旧启动。
    /// </summary>
    /// <param name="file">视频文件完整路径（支持 mp4/mkv/webm）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="OperationCanceledException">调用方取消了 <paramref name="cancellationToken"/>；仅被新的启动取代时静默返回。</exception>
    private async Task StartMediaPlayerAsync(string file, CancellationToken cancellationToken = default)
    {
        // 必须在第一个 await 之前接管：首播等转码可能要好几秒，接管若排在等待之后，这段时间里
        // DisposeVideoResource 取消不到本次启动，窗口激活时的兜底重启也看不到它，切走后旧视频可能又被拉起来。
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previousCts = _startMediaPlayerCts;
        _startMediaPlayerCts = cts;
        previousCts?.Cancel();

        MediaSource? source = null;
        InMemoryRandomAccessStream? memoryStream = null;
        string requestedFile = file;
        try
        {
            // 解不动的 VP9（Profile 1 / RGB）若已转码成 H.264 就改播产物，原片随后在后台删除。
            file = _videoTranscodeService.GetPlaybackFile(file);
            if (HevcHelper.IsHevcDecoderRequiredButMissing(file))
            {
                // 缺 HEVC 解码器时 MediaPlayer 不报错，只放声音、一帧画面都不出，背景会一直空着：干脆不播，显示默认图并提示安装扩展。
                _logger.LogWarning("HEVC decoder is not available, skip playing video background '{File}'", file);
                ShowUndecodableVideoFallback(requestedFile, missingHevcDecoder: true, isHevc: true);
                return;
            }
            if (Path.GetExtension(file).Equals(".webm", StringComparison.OrdinalIgnoreCase))
            {
                bool decoderInstalled = VP9Helper.IsVP9DecoderInstalled();
                bool vp8 = VP9Helper.IsVP8VideoFile(file);
                if (vp8)
                {
                    if (!decoderInstalled)
                    {
                        _needToInstallVp9VideoExtension = true;
                    }
                }
                else
                {
                    bool highProfileOrRgb = VP9Helper.IsVP9HighProfileOrRGB(file);
                    // 高 Profile 或 RGB 格式官方扩展不支持，必须使用我们提供的 libvpx 软件解码器
                    if (!decoderInstalled || highProfileOrRgb)
                    {
                        VP9Helper.RegisterVP9Decoder(true);
                    }
                    if (highProfileOrRgb)
                    {
                        // 首播高 Profile / RGB 的 VP9 先等 libvpx 转成 H.264 再播，避免软解与转码同时抢 CPU。
                        // 必须排在注册之后：转码借用这份注册，自己不注册（见 VideoTranscodeService.EnsureTranscodedAsync）。
                        file = await _videoTranscodeService.EnsureTranscodedAsync(file, cts.Token);
                    }
                    if (!decoderInstalled && !highProfileOrRgb)
                    {
                        SuggestToInstallVP9Decoder();
                    }
                }
            }
            // 无论是否 webm，只要是视频背景都注册 Vorbis（部分 mkv/webm 可能包含 Vorbis 音频）
            VP9Helper.RegisterVorbisDecoder();

            // 默认设备已知建不了音频流时换备用设备；一个能用的都没有就不播，改显示静态画面
            (bool audioAvailable, DeviceInformation? audioDevice) = await MediaAudioOutputHelper.SelectRenderDeviceAsync();
            cts.Token.ThrowIfCancellationRequested();
            if (!audioAvailable)
            {
                DisposeMediaPlayback();
                ShowVideoAudioUnavailableFallback(requestedFile);
                return;
            }

            (source, memoryStream) = await CreateVideoMediaSourceAsync(file, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_startMediaPlayerCts, cts))
            {
                source.Dispose();
                memoryStream?.Dispose();
                return;
            }
            if (IsDisplayOff())
            {
                // 熄屏期间不建播放器（建了就空转，见 _videoPlayerReleasedForDisplayOff），例如熄屏时音频设备变化触发的重建；亮屏再建
                source.Dispose();
                memoryStream?.Dispose();
                DisposeMediaPlayback();
                _videoPlayerReleasedForDisplayOff = true;
                _logger.LogInformation("Display is off, defer starting video background player: '{File}'", requestedFile);
                return;
            }

            DisposeMediaPlayback();
            _mediaSource = source;
            _mediaStream = memoryStream;
            source = null;
            memoryStream = null;

            // 套一层播放项才能监听视频轨打开失败：缺解码器不会有 MediaFailed，见 VideoTrack_OpenFailed。
            _mediaPlaybackItem = new MediaPlaybackItem(_mediaSource);
            _mediaPlaybackItem.VideoTracksChanged += MediaPlaybackItem_VideoTracksChanged;
            _mediaPlaybackFile = requestedFile;
            _audioUnavailableVideoFile = null;
            _videoAudioDevice = audioDevice;
            _videoAudioDeviceId = audioDevice?.Id ?? MediaAudioOutputHelper.GetDefaultRenderDeviceId();

            _mediaPlayer = new MediaPlayer
            {
                IsLoopingEnabled = true,
                // 备用设备上一律音量 0：用户设的音量只对默认设备有意义，别让声音从意料之外的设备里出来
                Volume = audioDevice is null ? GetEffectiveVideoVolume() / 100.0 : 0,
                IsMuted = false,
                // 关键：启用帧服务器模式，后续通过 VideoFrameAvailable + CopyFrameToVideoSurface 手动获取帧
                IsVideoFrameServerEnabled = true,
            };
            if (audioDevice is not null)
            {
                _mediaPlayer.AudioDevice = audioDevice;
                _logger.LogInformation("Video background plays on fallback audio output device '{Device}' with volume 0: '{File}'", audioDevice.Name, requestedFile);
            }
            _mediaPlayer.Source = _mediaPlaybackItem;
            _mediaPlayer.CommandManager.IsEnabled = false;
            _mediaPlayer.SystemMediaTransportControls.IsEnabled = false;
            _mediaPlayer.VideoFrameAvailable += MediaPlayer_VideoFrameAvailable;
            _mediaPlayer.MediaFailed += MediaPlayer_MediaFailed;
            _mediaPlayer.Play();
        }
        catch (OperationCanceledException)
        {
            source?.Dispose();
            memoryStream?.Dispose();
            if (cancellationToken.IsCancellationRequested)
            {
                // 调用方（背景更新）已被新一轮取代：继续上抛，别让它把过期的背景文件与背景状态写回去
                throw;
            }
        }
        catch (Exception ex)
        {
            source?.Dispose();
            memoryStream?.Dispose();
            _logger.LogError(ex, "Start media player");
        }
        finally
        {
            if (ReferenceEquals(_startMediaPlayerCts, cts))
            {
                _startMediaPlayerCts = null;
            }
            cts.Dispose();
        }
    }


    /// <summary>
    /// 创建视频背景的 MediaSource。
    /// 小文件拷入 <see cref="InMemoryRandomAccessStream"/> 供循环播放；否则或失败时回退到文件 URI。
    /// </summary>
    /// <param name="file">视频文件完整路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>媒体源，以及内存播放时需要一直拿着的流（文件 URI 时为 null）。</returns>
    private async Task<(MediaSource Source, InMemoryRandomAccessStream? Stream)> CreateVideoMediaSourceAsync(string file, CancellationToken cancellationToken)
    {
        string? contentType = BackgroundService.GetVideoContentType(file);
        long length = 0;
        try
        {
            length = new FileInfo(file).Length;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Get video background file size failed, fallback to file");
        }

        if (contentType is not null && length > 0 && length <= InMemoryVideoBackgroundMaxBytes)
        {
            InMemoryRandomAccessStream? memory = null;
            try
            {
                memory = new InMemoryRandomAccessStream();
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await RandomAccessStream.CopyAsync(fs.AsRandomAccessStream(), memory).AsTask(cancellationToken);
                }
                cancellationToken.ThrowIfCancellationRequested();
                memory.Seek(0);
                MediaSource source = MediaSource.CreateFromStream(memory, contentType);
                InMemoryRandomAccessStream stream = memory;
                memory = null;
                return (source, stream);
            }
            catch (OperationCanceledException)
            {
                memory?.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                memory?.Dispose();
                _logger.LogWarning(ex, "Load video background into memory failed, fallback to file");
            }
        }

        return (MediaSource.CreateFromUri(new Uri(file)), null);
    }


    /// <summary>
    /// 设置官方视频类型背景（GameBackground.BACKGROUND_TYPE_VIDEO）。
    /// 启动播放器后异步加载主题叠加层（overlay）和强调色来源图片。
    /// </summary>
    /// <param name="gameBackground">包含视频和主题 overlay 信息的背景对象。</param>
    /// <param name="filePath">已下载的视频文件路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private async Task SetVideoBackgroundAsync(GameBackground gameBackground, string filePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (BackgroundService.FileIsSupportedVideo(filePath))
        {
            await StartMediaPlayerAsync(filePath, cancellationToken);
            // overlay 和强调色可以异步加载，不阻塞主流程
            _ = PrepareVideoOverlayImageAsync(gameBackground.Theme.Url, cancellationToken);
            _ = ChangeAccentColorToImageFileAsync(gameBackground.Background.Url, cancellationToken);
        }
        else
        {
            // 极少数情况官方返回的“视频背景”实际是图片，降级处理
            string overlayPath = await _backgroundService.GetBackgroundFileAsync(gameBackground.Theme.Url, cancellationToken);
            using var fs1 = File.OpenRead(filePath);
            using var bitmap = await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), fs1.AsRandomAccessStream(), 96);
            using var fs2 = File.OpenRead(overlayPath);
            using var overlay = await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), fs2.AsRandomAccessStream(), 96);
            var imageSource = new CanvasImageSource(CanvasDevice.GetSharedDevice(), bitmap.SizeInPixels.Width, bitmap.SizeInPixels.Height, 96);
            using (var ds = imageSource.CreateDrawingSession(Microsoft.UI.Colors.Transparent))
            {
                ds.DrawImage(bitmap);
                Rect source = new Rect(0, 0, overlay.SizeInPixels.Width, overlay.SizeInPixels.Height);
                Rect dest = new Rect(0, 0, imageSource.SizeInPixels.Width, imageSource.SizeInPixels.Height);
                ds.DrawImage(overlay, dest, source, 1, CanvasImageInterpolation.HighQualityCubic);
            }
            BackgroundImageSource = imageSource;
            if (bitmap.Format is Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized)
            {
                try
                {
                    Color? color = await Task.Run(() =>
                    {
                        Color? color = AccentColorHelper.GetAccentColor(bitmap.GetPixelBytes(), (int)bitmap.SizeInPixels.Width, (int)bitmap.SizeInPixels.Height);
                        return color;
                    });
                    if (color is not null)
                    {
                        AccentColorHelper.ChangeAppAccentColor(color);
                        AppConfig.AccentColor = color?.ToHex() ?? null;
                    }
                }
                catch { }
            }

        }
    }


    private void MediaPlayer_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        Exception? error = args.ExtendedErrorCode;
        if (MediaAudioOutputHelper.IsAudioOutputError(error))
        {
            // 建不了音频流与视频能否解码无关，不提示「视频解码失败」：回 UI 线程换个输出设备重建
            DispatcherQueue?.TryEnqueue(() => OnVideoAudioOutputFailed(sender, error));
            return;
        }
        _logger.LogError(error, "Media player failed.");
        if (_needToInstallVp9VideoExtension)
        {
            InAppToast.MainWindow?.ShowWithButton(InfoBarSeverity.Warning, null, Lang.AppBackground_VideoDecodingFailedPleaseInstallTheVP9VideoExtensions, Lang.Common_Download, async () => await Launcher.LaunchUriAsync(new("https://apps.microsoft.com/detail/9n4d0msmp0pt")));
            _needToInstallVp9VideoExtension = false;
        }
        else
        {
            InAppToast.MainWindow?.Warning(Lang.AppBackground_VideoDecodingFailed);
        }
    }


    /// <summary>
    /// 当前播放器的音频输出设备建不了流（实测 0x8889000F）：记下这个设备，换下一个能用的设备重建播放器；
    /// 重试已没有进展（拿不到设备 ID 或它早就记过）时改显示静态画面，防止来回循环。
    /// 回到 UI 线程后先确认仍是当前播放器，已经换了背景就不管。
    /// </summary>
    /// <param name="player">报错的播放器。</param>
    /// <param name="error">MediaFailed 的 ExtendedErrorCode。</param>
    private void OnVideoAudioOutputFailed(MediaPlayer player, Exception? error)
    {
        if (!ReferenceEquals(player, _mediaPlayer) || _mediaPlaybackFile is not string file)
        {
            return;
        }
        string? deviceId = _videoAudioDeviceId;
        _ = LogVideoAudioOutputFailedAsync(error, deviceId, _videoAudioDevice?.Name, file);
        if (_videoAudioDevice is null && _videoAudioRecoveryRebuilt)
        {
            // 探测说默认设备恢复了，真播起来却还是建不了流：拉长窗口激活时的检查间隔，免得每次激活都把视频重启一遍
            _videoAudioRecoveryCheckInterval = TimeSpan.FromTicks(Math.Min(_videoAudioRecoveryCheckInterval.Ticks * 2, MaxVideoAudioRecoveryCheckInterval.Ticks));
        }
        _videoAudioRecoveryRebuilt = false;
        bool progressed = MediaAudioOutputHelper.MarkBroken(deviceId);
        // 同步释放并接管：中间若留出空窗，窗口激活的兜底分支会对失败的播放器 Play() 或另起一次启动
        DisposeMediaPlayback();
        if (progressed)
        {
            _ = StartMediaPlayerAsync(file);
        }
        else
        {
            ShowVideoAudioUnavailableFallback(file);
        }
    }


    /// <summary>
    /// 记录音频输出设备不可用的日志，带上设备名。查设备名是异步的，所以单独拿出来，不阻塞换设备重建。
    /// </summary>
    private async Task LogVideoAudioOutputFailedAsync(Exception? error, string? deviceId, string? deviceName, string file)
    {
        try
        {
            deviceName ??= await MediaAudioOutputHelper.GetDeviceNameAsync(deviceId);
            _logger.LogWarning(error, "Audio output device unavailable, cannot create audio stream on '{Device}' ({DeviceId}) for video background: '{File}'", deviceName, deviceId, file);
        }
        catch { }
    }


    /// <summary>
    /// 默认设备和全部备用设备都建不了音频流时的退路：不播视频，显示静态画面——这个视频出过画面就定格在当前帧，否则显示默认背景图。
    /// 与视频能否解码无关，不提示「视频解码失败」；「音频输出设备不可用」每次运行只提示一次。
    /// 默认设备恢复后由 <see cref="TryRecoverVideoAudioOutputAsync"/> 重新播放。
    /// </summary>
    /// <param name="file">视频背景文件（转码前的原始路径）。</param>
    private void ShowVideoAudioUnavailableFallback(string file)
    {
        _audioUnavailableVideoFile = file;
        _logger.LogWarning("No audio output device can create audio stream, show still image instead of video background: '{File}'", file);
        if (!FreezeVideoDisplay())
        {
            // 没有可定格的画面：丢掉视频表面，恢复播放后第一帧才会把图源切回视频
            _videoSurface?.Dispose();
            _videoSurface = null;
            _videoImageSource = null;
            BackgroundImageSource = new BitmapImage(new Uri("ms-appx:///Assets/Image/UI_CutScene_1130320101A.png"));
        }
        if (!_videoAudioUnavailableToastShown)
        {
            _videoAudioUnavailableToastShown = true;
            InAppToast.MainWindow?.Warning(null, Lang.AppBackground_AudioOutputUnavailableVideoPaused);
        }
    }


    /// <summary>
    /// 默认播放设备变化（如拔插耳机、在系统里切换输出）。在备用设备上播放或显示着静态画面时，立即检查新的默认设备能否建流。
    /// </summary>
    private void MediaDevice_DefaultAudioRenderDeviceChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args)
    {
        if (args.Role is not AudioDeviceRole.Default)
        {
            return;
        }
        DispatcherQueue?.TryEnqueue(() => _ = TryRecoverVideoAudioOutputAsync(defaultDeviceChanged: true));
    }


    /// <summary>
    /// 视频背景正在备用音频设备上播放，或因音频设备都不可用而显示静态画面时，检查系统默认设备现在能否建流；
    /// 能的话用默认设备重建播放器（恢复用户音量）。默认设备变化时立即检查，窗口激活时按间隔检查。
    /// <para>
    /// 实测故障里坏掉的耳机一直是默认设备、默认设备变化事件不会来，所以窗口激活时也要查。查法是 AudioGraph 试建流，不出声，
    /// 不会像直接重建播放器那样每次激活都把视频重启一遍。
    /// </para>
    /// </summary>
    /// <param name="defaultDeviceChanged">是否由默认设备变化触发；是则不受检查间隔限制，并重置间隔。</param>
    private async Task TryRecoverVideoAudioOutputAsync(bool defaultDeviceChanged)
    {
        if (_videoAudioRecoveryRunning || (_videoAudioDevice is null && _audioUnavailableVideoFile is null))
        {
            return;
        }
        if (defaultDeviceChanged)
        {
            _videoAudioRecoveryCheckInterval = VideoAudioRecoveryCheckInterval;
            _videoAudioRecoveryRebuilt = false;
        }
        else if (Environment.TickCount64 < _nextVideoAudioRecoveryCheck)
        {
            return;
        }
        _videoAudioRecoveryRunning = true;
        try
        {
            bool available = await MediaAudioOutputHelper.ProbeDefaultRenderDeviceAsync();
            _nextVideoAudioRecoveryCheck = Environment.TickCount64 + (long)_videoAudioRecoveryCheckInterval.TotalMilliseconds;
            // 正在换背景或已有一次启动在进行：新的启动自己会挑设备，这里不插手
            if (!available || IsUpdateBackgroundRunning || _startMediaPlayerCts is not null)
            {
                return;
            }
            if (_audioUnavailableVideoFile is string still && still == _lastBackgroundFile)
            {
                _logger.LogInformation("Default audio output device is available again, restart video background: '{File}'", still);
                _videoAudioRecoveryRebuilt = true;
                _ = StartMediaPlayerAsync(still);
            }
            else if (_videoAudioDevice is not null && _mediaPlaybackFile is string file)
            {
                _logger.LogInformation("Default audio output device is available again, move video background back from '{Device}': '{File}'", _videoAudioDevice.Name, file);
                // 先把当前画面定格，等默认设备上的新播放器画出第一帧再切回视频表面，不会闪一下
                FreezeVideoDisplay();
                _videoAudioRecoveryRebuilt = true;
                _ = StartMediaPlayerAsync(file);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Recover audio output device of video background");
        }
        finally
        {
            _videoAudioRecoveryRunning = false;
        }
    }


    /// <summary>
    /// 给新加入的视频轨挂上 <see cref="VideoTrack_OpenFailed"/>（实测循环播放不会重复加入）。
    /// 不拿 SupportInfo.DecoderStatus 提前下结论：它只看这种编码有没有注册过解码器（VP9 Profile 1 一帧都解不出也报 FullySupported），
    /// 也无法确认算不算本进程用 MFTRegisterLocal 注册的 libvpx，没装 VP9 扩展时可能把能播的 webm 误判成解不了。
    /// </summary>
    private void MediaPlaybackItem_VideoTracksChanged(MediaPlaybackItem sender, IVectorChangedEventArgs args)
    {
        try
        {
            if (args.CollectionChange is CollectionChange.ItemInserted && args.Index < sender.VideoTracks.Count)
            {
                sender.VideoTracks[(int)args.Index].OpenFailed += VideoTrack_OpenFailed;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Watch video track of video background");
        }
    }


    /// <summary>
    /// 视频轨打开失败。系统里没有对应解码器时 MediaPlayer 不触发 MediaFailed，只报这个（实测 0xC00D5212，找不到解码器），
    /// 声音照放、进度照走，帧却一帧都不来，背景会一直空着。于是停掉播放，改显示默认图并提示。
    /// 回到 UI 线程后先确认仍是当前播放项，已经换了背景就不管。
    /// </summary>
    private void VideoTrack_OpenFailed(VideoTrack sender, VideoTrackOpenFailedEventArgs args)
    {
        MediaPlaybackItem? item = null;
        string? subtype = null;
        MediaDecoderStatus status = default;
        try
        {
            item = sender.PlaybackItem;
            subtype = sender.GetEncodingProperties().Subtype;
            status = sender.SupportInfo.DecoderStatus;
        }
        catch { }
        Exception? error = args.ExtendedError;
        DispatcherQueue?.TryEnqueue(() =>
        {
            if (item is null || !ReferenceEquals(item, _mediaPlaybackItem) || _mediaPlaybackFile is not string file)
            {
                return;
            }
            _logger.LogWarning(error, "Video track of video background failed to open (subtype {Subtype}, decoder status {Status}): '{File}'", subtype, status, file);
            DisposeMediaPlayback();
            bool isHevc = string.Equals(subtype, MediaEncodingSubtypes.Hevc, StringComparison.OrdinalIgnoreCase);
            ShowUndecodableVideoFallback(file, missingHevcDecoder: false, isHevc: isHevc);
        });
    }


    /// <summary>
    /// 视频背景解不了时的退路：记下该文件，显示默认背景图并提示。设置里的背景选择不动，装好解码器后还能恢复。
    /// </summary>
    /// <param name="file">解不了的背景文件（转码前的原始路径）。</param>
    /// <param name="missingHevcDecoder">是否因系统缺 HEVC 解码器在播放前被拦下；是的话装好扩展后会自动重试。</param>
    /// <param name="isHevc">视频是否为 HEVC：是则提示安装 HEVC 视频扩展，否则只提示解码失败。</param>
    private void ShowUndecodableVideoFallback(string file, bool missingHevcDecoder, bool isHevc)
    {
        _undecodableVideoFile = file;
        _undecodableVideoMissingHevcDecoder = missingHevcDecoder;
        BackgroundImageSource = new BitmapImage(new Uri("ms-appx:///Assets/Image/UI_CutScene_1130320101A.png"));
        if (isHevc)
        {
            HevcVideoExtensionToast.Show();
        }
        else
        {
            InAppToast.MainWindow?.Warning(Lang.AppBackground_VideoDecodingFailed);
        }
    }


    /// <summary>
    /// 因缺 HEVC 解码器没播的视频背景，在解码器装上之后可以重试。窗口激活、再次设为同一背景时都会检查。
    /// </summary>
    /// <param name="file">当前背景文件。</param>
    private bool CanRetryUndecodableVideo(string? file)
    {
        return file is not null
            && file == _undecodableVideoFile
            && _undecodableVideoMissingHevcDecoder
            && HevcHelper.IsHevcDecoderAvailable();
    }


    /// <summary>
    /// 视频帧可用回调（帧服务器模式）。
    /// 把解码后的帧拷贝到 Win2D 表面，再合成 overlay 后作为背景源。
    /// 注意：必须通过 DispatcherQueue 切回 UI 线程操作 Win2D 对象。
    /// </summary>
    private void MediaPlayer_VideoFrameAvailable(MediaPlayer sender, object args)
    {
        // 避免同一时刻多个帧重叠处理
        if (_videoSemaphore.CurrentCount == 0)
        {
            return;
        }
        _videoSemaphore.Wait();
        DispatcherQueue?.TryEnqueue(() =>
        {
            try
            {
                if (_videoSurface is null || _videoImageSource is null)
                {
                    _videoSurface?.Dispose();
                    int width = (int)sender.PlaybackSession.NaturalVideoWidth;
                    int height = (int)sender.PlaybackSession.NaturalVideoHeight;
                    _videoSurface = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), width, height, 96);
                    _videoImageSource = new CanvasImageSource(CanvasDevice.GetSharedDevice(), width, height, 96);
                    // 冻结期间屏幕上是 CPU 位图，这里先不要把空的 SurfaceImageSource 设回去。
                    if (!_videoDisplayFrozen && IsMainWindowVisible())
                    {
                        BackgroundImageSource = _videoImageSource;
                    }
                }
                // 将 MF 解码帧拷贝到 Direct2D 表面（窗口隐藏时这张纹理仍可用）。
                sender.CopyFrameToVideoSurface(_videoSurface);
                if (!IsMainWindowVisible())
                {
                    // 托盘里随机换到的新视频：冻成 CPU 位图，恢复时直接看到新角色，而不是先闪旧好感视频。
                    WriteableBitmap? still = TryCreateFrozenVideoBitmap();
                    if (still is not null)
                    {
                        PlacehoderImageSource = still;
                        BackgroundImageSource = still;
                        _videoDisplayFrozen = true;
                        _resumeVideoSurfaceOnNextFrame = false;
                    }
                    sender.Pause();
                    return;
                }
                using var ds = _videoImageSource.CreateDrawingSession(Microsoft.UI.Colors.Transparent);
                ds.DrawImage(_videoSurface);
                if (_videoOverlayImage is not null)
                {
                    Rect source = new Rect(0, 0, _videoOverlayImage.SizeInPixels.Width, _videoOverlayImage.SizeInPixels.Height);
                    Rect dest = new Rect(0, 0, _videoImageSource.SizeInPixels.Width, _videoImageSource.SizeInPixels.Height);
                    ds.DrawImage(_videoOverlayImage, dest, source, 1, CanvasImageInterpolation.HighQualityCubic);
                }
                if (_videoDisplayFrozen || _resumeVideoSurfaceOnNextFrame)
                {
                    BackgroundImageSource = _videoImageSource;
                    _resumeVideoSurfaceOnNextFrame = false;
                    _videoDisplayFrozen = false;
                }
            }
            catch
            {
                // 藏过窗口后 SurfaceImageSource 可能已经失效，丢掉让下一帧重建。
                if (_videoDisplayFrozen || _resumeVideoSurfaceOnNextFrame)
                {
                    _videoSurface?.Dispose();
                    _videoSurface = null;
                    _videoImageSource = null;
                }
            }
            finally
            {
                _videoSemaphore.Release();
            }
        });
    }


    /// <summary>
    /// 把当前正在显示的视频画面（视频帧 + 主题叠加图）拍成一张独立的 <see cref="CanvasImageSource"/>，
    /// 供切换背景期间当占位图用。
    /// <para>
    /// 不复用即将被弃用的 <see cref="_videoImageSource"/>：它是 SurfaceImageSource，表面内容归合成器所有，
    /// 窗口隐藏过或停止绘制之后未必还在，拿来当占位图可能是一片空白。这里另建一张并立刻画上内容，
    /// 只需要撑过新背景准备好之前那一两秒。<see cref="_videoSurface"/> 是普通的 D3D 纹理，隐藏不会丢内容。
    /// </para>
    /// </summary>
    /// <returns>快照图源；当前不是视频背景或抓取失败时返回 null。</returns>
    private CanvasImageSource? TryCaptureVideoFrameSnapshot()
    {
        try
        {
            if (_videoSurface is null)
            {
                return null;
            }
            int width = (int)_videoSurface.SizeInPixels.Width;
            int height = (int)_videoSurface.SizeInPixels.Height;
            if (width <= 0 || height <= 0)
            {
                return null;
            }
            CanvasImageSource snapshot = new CanvasImageSource(CanvasDevice.GetSharedDevice(), width, height, 96);
            using (CanvasDrawingSession ds = snapshot.CreateDrawingSession(Microsoft.UI.Colors.Transparent))
            {
                ds.DrawImage(_videoSurface);
                if (_videoOverlayImage is not null)
                {
                    Rect source = new Rect(0, 0, _videoOverlayImage.SizeInPixels.Width, _videoOverlayImage.SizeInPixels.Height);
                    Rect dest = new Rect(0, 0, width, height);
                    ds.DrawImage(_videoOverlayImage, dest, source, 1, CanvasImageInterpolation.HighQualityCubic);
                }
            }
            return snapshot;
        }
        catch (Exception ex)
        {
            // 抓不到就退回原来的行为（占位图接手旧图源），不影响背景切换本身。
            _logger.LogWarning(ex, "Capture video frame snapshot for placeholder");
            return null;
        }
    }


    /// <summary>
    /// 把当前视频帧（含 overlay）读回 CPU，做成 <see cref="WriteableBitmap"/>。
    /// 给窗口隐藏/托盘恢复用：合成器不会丢掉这份像素。
    /// </summary>
    /// <returns>冻结帧；当前不是视频背景或抓取失败时返回 null。</returns>
    private WriteableBitmap? TryCreateFrozenVideoBitmap()
    {
        try
        {
            if (_videoSurface is null)
            {
                return null;
            }
            int width = (int)_videoSurface.SizeInPixels.Width;
            int height = (int)_videoSurface.SizeInPixels.Height;
            if (width <= 0 || height <= 0)
            {
                return null;
            }
            using CanvasRenderTarget composed = new(CanvasDevice.GetSharedDevice(), width, height, 96);
            using (CanvasDrawingSession ds = composed.CreateDrawingSession())
            {
                ds.DrawImage(_videoSurface);
                if (_videoOverlayImage is not null)
                {
                    Rect source = new Rect(0, 0, _videoOverlayImage.SizeInPixels.Width, _videoOverlayImage.SizeInPixels.Height);
                    Rect dest = new Rect(0, 0, width, height);
                    ds.DrawImage(_videoOverlayImage, dest, source, 1, CanvasImageInterpolation.HighQualityCubic);
                }
            }
            byte[] pixelBytes = composed.GetPixelBytes();
            WriteableBitmap still = new(width, height);
            using (Stream stream = still.PixelBuffer.AsStream())
            {
                stream.Write(pixelBytes, 0, pixelBytes.Length);
            }
            still.Invalidate();
            return still;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Freeze video frame for window hide");
            return null;
        }
    }


    /// <summary>
    /// 窗口隐藏前把视频画面冻成静态图并暂停播放。播放器不释放，恢复后等下一帧再切回视频表面。
    /// </summary>
    private void FreezeVideoDisplayAndPause()
    {
        FreezeVideoDisplay();
        _mediaPlayer?.Pause();
    }


    /// <summary>
    /// 把视频画面冻成静态图顶上，播放器不动。之后谁画出下一帧，谁就把图源切回视频表面（见 <see cref="MediaPlayer_VideoFrameAvailable"/>）。
    /// </summary>
    /// <returns>当前没有视频画面或抓取失败时返回 false。</returns>
    private bool FreezeVideoDisplay()
    {
        WriteableBitmap? still = TryCreateFrozenVideoBitmap();
        if (still is null)
        {
            return false;
        }
        PlacehoderImageSource = still;
        BackgroundImageSource = still;
        _videoDisplayFrozen = true;
        _resumeVideoSurfaceOnNextFrame = false;
        return true;
    }


    /// <summary>
    /// 主窗口是否处于可见状态。隐藏到托盘后 <see cref="CanvasImageSource"/> 不可靠，要用 CPU 位图顶上。
    /// </summary>
    private static bool IsMainWindowVisible()
    {
        try
        {
            return MainWindow.Current.AppWindow.IsVisible;
        }
        catch
        {
            return true;
        }
    }


    /// <summary>
    /// 主窗口是否正摆在用户眼前：可见、未最小化、会话未锁屏。亮屏后据此决定立即重建视频播放器，还是留给窗口激活。
    /// </summary>
    private static bool IsMainWindowShowing()
    {
        try
        {
            MainWindow window = MainWindow.Current;
            return window.AppWindow.IsVisible
                && window.AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized }
                && !window.IsSessionLocked;
        }
        catch
        {
            return false;
        }
    }


    /// <summary>
    /// 当前会话的显示器是否已关闭。
    /// </summary>
    private static bool IsDisplayOff()
    {
        try
        {
            return MainWindow.Current?.IsDisplayOff ?? false;
        }
        catch
        {
            return false;
        }
    }


    /// <summary>
    /// 熄屏：先把当前画面冻成 CPU 位图，再释放播放器。Win2D 表面、叠加图和解码器注册都保留，亮屏后直接重建。
    /// 不能只 Pause：暂停的播放器熄屏后照样空转（见 <see cref="_videoPlayerReleasedForDisplayOff"/>）。
    /// </summary>
    private void ReleaseVideoPlayerForDisplayOff()
    {
        if (_mediaPlayer is null && _startMediaPlayerCts is null)
        {
            return;
        }
        if (!_videoDisplayFrozen)
        {
            FreezeVideoDisplay();
        }
        _startMediaPlayerCts?.Cancel();
        DisposeMediaPlayback();
        _videoPlayerReleasedForDisplayOff = true;
        _logger.LogInformation("Display is off, release video background player: '{File}'", _lastBackgroundFile);
    }


    /// <summary>
    /// 亮屏：熄屏时释放过播放器，且主窗口正摆在眼前（未隐藏、未最小化、未锁屏）时立即重建续播。
    /// 其余情况交给窗口激活时的兜底重启（<see cref="OnMainWindowStateChanged"/> 的 Activate 分支），与锁屏后靠激活续播的行为一致。
    /// </summary>
    private void RestoreVideoPlayerAfterDisplayOn()
    {
        if (!_videoPlayerReleasedForDisplayOff)
        {
            return;
        }
        _videoPlayerReleasedForDisplayOff = false;
        if (_mediaPlayer is not null || IsUpdateBackgroundRunning || !IsMainWindowShowing() || !BackgroundService.FileIsSupportedVideo(_lastBackgroundFile))
        {
            return;
        }
        _logger.LogInformation("Display is on, restart video background player: '{File}'", _lastBackgroundFile);
        _ = StartMediaPlayerAsync(_lastBackgroundFile!);
    }


    /// <summary>
    /// 藏到托盘后、窗口仍不可见时换好感壁纸。这样 Activate 把窗口拉回来时已经是新角色，
    /// 不会先把上一张好感视频画出来再闪过去（切游戏不会有这个问题，因为那时屏幕上还是别的游戏）。
    /// </summary>
    public void BeginShuffleWhileHidden()
    {
        try
        {
            if (CurrentGameId is null)
            {
                return;
            }
            if (!_favorWallpaperService.TryShuffleWallpaper(CurrentGameId.GameBiz))
            {
                return;
            }
            if (BackgroundImageSource is not null)
            {
                PlacehoderImageSource = BackgroundImageSource;
                BackgroundImageSource = null;
            }
            _resumeVideoSurfaceOnNextFrame = false;
            _videoDisplayFrozen = true;
            _ = UpdateBackgroundAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Shuffle wallpaper while main window hidden");
        }
    }


    /// <summary>
    /// 异步准备视频背景的主题叠加图片（通常是半透明主题图层）。
    /// </summary>
    /// <param name="url">叠加图片的网络地址。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private async Task PrepareVideoOverlayImageAsync(string url, CancellationToken cancellationToken = default)
    {
        try
        {
            string filePath = await _backgroundService.GetBackgroundFileAsync(url, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            _videoOverlayImage?.Dispose();
            using var fs = File.OpenRead(filePath);
            _videoOverlayImage = await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), fs.AsRandomAccessStream(), 96);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Prepare video overlay image");
        }
    }


    /// <summary>
    /// 从视频背景对应的强调色来源图片中提取并应用强调色（异步后台线程读取像素）。
    /// </summary>
    private async Task ChangeAccentColorToImageFileAsync(string url, CancellationToken cancellationToken = default)
    {
        try
        {
            Color? color = await Task.Run(async () =>
            {
                string filePath = await _backgroundService.GetBackgroundFileAsync(url, cancellationToken);
                if (cancellationToken.IsCancellationRequested)
                {
                    return null;
                }
                using var fs = File.OpenRead(filePath);
                var decoder = await BitmapDecoder.CreateAsync(fs.AsRandomAccessStream());
                var pixelData = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
                Color? color = AccentColorHelper.GetAccentColor(pixelData.DetachPixelData(), (int)decoder.PixelWidth, (int)decoder.PixelHeight);
                return color;
            });
            if (color is not null)
            {
                AccentColorHelper.ChangeAppAccentColor(color);
                AppConfig.AccentColor = color?.ToHex() ?? null;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Prepare video overlay image");
        }
    }


    /// <summary>
    /// 释放所有视频相关资源（MediaPlayer、内存视频流、Win2D 表面、叠加图、已注册的解码器 MFT）。
    /// 必须在切换背景、窗口隐藏过久、控件卸载时调用。
    /// </summary>
    private void DisposeVideoResource()
    {
        _startMediaPlayerCts?.Cancel();
        DisposeMediaPlayback();
        _undecodableVideoFile = null;
        _undecodableVideoMissingHevcDecoder = false;
        _audioUnavailableVideoFile = null;
        _videoDisplayFrozen = false;
        _resumeVideoSurfaceOnNextFrame = false;
        _videoSurface?.Dispose();
        _videoSurface = null;
        _videoImageSource = null;
        _videoOverlayImage?.Dispose();
        _videoOverlayImage = null;
        // 主动注销我们注册的本地解码器
        VP9Helper.UnregisterVP9Decoder(true);
        VP9Helper.UnregisterVorbisDecoder();
    }


    /// <summary>
    /// 释放播放器及其播放项、媒体源、内存流，不碰 Win2D 表面与解码器。
    /// </summary>
    private void DisposeMediaPlayback()
    {
        if (_mediaPlaybackItem is not null)
        {
            _mediaPlaybackItem.VideoTracksChanged -= MediaPlaybackItem_VideoTracksChanged;
            try
            {
                foreach (VideoTrack track in _mediaPlaybackItem.VideoTracks)
                {
                    track.OpenFailed -= VideoTrack_OpenFailed;
                }
            }
            catch { }
            _mediaPlaybackItem = null;
        }
        _mediaPlaybackFile = null;
        if (_mediaPlayer is not null)
        {
            // 必须先退订再 Dispose：已在飞行中的帧回调若在 Dispose 之后才跑到 UI 线程，
            // 会对已释放的 sender 取帧，并把定格的最后一帧清成空白。
            _mediaPlayer.VideoFrameAvailable -= MediaPlayer_VideoFrameAvailable;
            _mediaPlayer.MediaFailed -= MediaPlayer_MediaFailed;
            _mediaPlayer.Dispose();
        }
        _mediaPlayer = null;
        _videoAudioDevice = null;
        _videoAudioDeviceId = null;
        _mediaSource?.Dispose();
        _mediaSource = null;
        _mediaStream?.Dispose();
        _mediaStream = null;
    }

    /// <summary>
    /// 捕获当前实际渲染的背景快照（用于抽卡分享图等）。
    /// 静态图片直接返回原始文件路径。
    /// 视频背景：
    ///   - 官方背景视频 (CurrentGameBackground.Type == BACKGROUND_TYPE_VIDEO)：仅抓取纯视频帧，**移除 theme overlay 叠加图片**。
    ///   - 自定义视频：正常抓取（通常无 overlay）。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>可被 ImageLoader / CanvasBitmap 加载的本地图片路径；失败或无背景时返回 null。</returns>
    public async Task<string?> CaptureCurrentBackgroundSnapshotAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_lastBackgroundFile) || !BackgroundService.BackgroundFileExists(_lastBackgroundFile))
            {
                return null;
            }

            if (!BackgroundService.FileIsSupportedVideo(_lastBackgroundFile))
            {
                // 静态图片直接复用原始文件（与渲染器中“按实际样子”一致）
                return _lastBackgroundFile;
            }

            if (_lastBackgroundFile == _undecodableVideoFile || (_lastBackgroundFile == _audioUnavailableVideoFile && _videoSurface is null))
            {
                // 视频没能播放（解不了，或音频输出设备都不可用且一帧都没出过），界面上显示的是默认背景图
                string defaultImage = Path.Combine(AppContext.BaseDirectory, @"Assets\Image\UI_CutScene_1130320101A.png");
                return File.Exists(defaultImage) ? defaultImage : null;
            }

            // 视频：需要抓取当前合成帧，必须在 UI 线程操作 Win2D 资源
            if (DispatcherQueue is null || _videoSurface is null)
            {
                return null;
            }

            string folder = Path.Combine(AppConfig.CacheFolder, "cache", "share");
            Directory.CreateDirectory(folder);
            string tempPath = Path.Combine(folder, $"bg_snapshot_{DateTime.Now:yyyyMMddHHmmssfff}.png");

            var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

            // 匹配现有帧处理风格：Win2D 绘制必须在 Dispatcher (UI) 线程执行。
            // 仅将文件保存（IO）放到后台线程。
            bool dispatched = DispatcherQueue.TryEnqueue(() =>
            {
                CanvasRenderTarget? snapshot = null;
                try
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        tcs.TrySetResult(null);
                        return;
                    }

                    snapshot = new CanvasRenderTarget(
                        CanvasDevice.GetSharedDevice(),
                        _videoSurface.SizeInPixels.Width,
                        _videoSurface.SizeInPixels.Height,
                        96);

                    using (var ds = snapshot.CreateDrawingSession())
                    {
                        ds.Clear(Microsoft.UI.Colors.Transparent);
                        ds.DrawImage(_videoSurface);

                        // 仅当不是官方背景视频时才叠加 overlay
                        // 官方视频 (Type == BACKGROUND_TYPE_VIDEO) 需要移除主题叠加图片
                        bool isOfficialVideoBg = CurrentGameBackground?.Type == GameBackground.BACKGROUND_TYPE_VIDEO;
                        if (_videoOverlayImage is not null && !isOfficialVideoBg)
                        {
                            Rect src = new Rect(0, 0, _videoOverlayImage.SizeInPixels.Width, _videoOverlayImage.SizeInPixels.Height);
                            Rect dst = new Rect(0, 0, snapshot.SizeInPixels.Width, snapshot.SizeInPixels.Height);
                            ds.DrawImage(_videoOverlayImage, dst, src, 1f, CanvasImageInterpolation.HighQualityCubic);
                        }
                    }

                    // 将保存放到后台，snapshot 所有权转移到任务
                    var snapForSave = snapshot;
                    snapshot = null; // 防止外层 finally 误释放
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await using var fs = File.Create(tempPath);
                            await ImageSaver.SaveAsPngAsync(snapForSave, fs, ColorPrimaries.BT709);
                            tcs.TrySetResult(tempPath);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Save captured background snapshot");
                            tcs.TrySetResult(null);
                        }
                        finally
                        {
                            snapForSave?.Dispose();
                        }
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Capture video background snapshot frame");
                    snapshot?.Dispose();
                    tcs.TrySetResult(null);
                }
            });

            if (!dispatched)
            {
                tcs.TrySetResult(null);
            }

            return await tcs.Task;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CaptureCurrentBackgroundSnapshotAsync");
            return null;
        }
    }






    #endregion



    private void OnBackgroundChanged(object _, BackgroundChangedMessage message)
    {
        _ = UpdateBackgroundAsync(message.GameBackground);
    }


    private void OnMainWindowStateChanged(object _, MainWindowStateChangedMessage message)
    {
        try
        {
            if (message.Hide)
            {
                // 不要 Dispose 播放器：藏窗口丢掉的是合成器上的 SurfaceImageSource 像素，不是解码器。
                // 先把当前帧冻成 CPU 位图再 Pause，恢复时先看到这张图，等下一帧画完再切回视频。
                FreezeVideoDisplayAndPause();
            }
            else if (message.SessionLock)
            {
                _mediaPlayer?.Pause();
            }
            else if (message.DisplayOff)
            {
                ReleaseVideoPlayerForDisplayOff();
            }
            else if (message.DisplayOn)
            {
                RestoreVideoPlayerAfterDisplayOn();
            }
            else if (message.Activate)
            {
                // 关键：正在切换背景（UpdateBackgroundAsync 运行中）时不得在此兜底重启视频。
                // 从视频切换到图片时，DisposeVideoResource 已把 _mediaPlayer 置空，而 _lastBackgroundFile
                // 要等 await ChangeBackgroundImageAsync 完成后才更新为新图片；此空窗期内 _lastBackgroundFile 仍指向
                // 旧视频。若此时收到窗口激活消息（如从「图库」窗口把图片拖到首页，落点激活主窗口），
                // 兜底分支会用这个过期路径把刚释放的视频重新拉起，其帧回调再覆盖掉刚设好的图片，表现为「更换失败」。
                // 从托盘恢复且随机换壁纸时同样会进 UpdateBackgroundAsync，续播交给那边，不要在这里 Play。
                if (IsUpdateBackgroundRunning)
                {
                    return;
                }
                if (_checkFolderBackgroundOnActivate)
                {
                    _checkFolderBackgroundOnActivate = false;
                    if (BackgroundService.IsFolderBackground(CurrentGameId))
                    {
                        _ = UpdateBackgroundAsync();
                        return;
                    }
                }
                if (_undecodableVideoFile is not null && _undecodableVideoFile == _lastBackgroundFile)
                {
                    // 解不了的视频背景不走下面的兜底重启，否则每次激活都会重试、重弹提示。
                    // 但如果是缺 HEVC 解码器，用户可能刚从商店装完扩展回来，这时重新更新一次背景就能播了。
                    if (CanRetryUndecodableVideo(_lastBackgroundFile))
                    {
                        _ = UpdateBackgroundAsync();
                    }
                }
                else if (_audioUnavailableVideoFile is not null && _audioUnavailableVideoFile == _lastBackgroundFile)
                {
                    // 音频输出设备都建不了流、显示着静态画面：同样不走兜底重启（还会失败），只检查默认设备是否已恢复
                    _ = TryRecoverVideoAudioOutputAsync(defaultDeviceChanged: false);
                }
                else if (_mediaPlayer is null && _startMediaPlayerCts is null && BackgroundService.FileIsSupportedVideo(_lastBackgroundFile))
                {
                    // 兜底：若播放器曾在其他路径被释放，则重新开始解码渲染背景视频
                    _ = StartMediaPlayerAsync(_lastBackgroundFile!);
                    if (CurrentGameBackground?.Type is GameBackground.BACKGROUND_TYPE_VIDEO && CurrentGameBackground.Theme?.Url is string url && !string.IsNullOrEmpty(url))
                    {
                        _ = PrepareVideoOverlayImageAsync(url);
                    }
                }
                else if (_mediaPlayer is not null)
                {
                    if (_videoDisplayFrozen)
                    {
                        _resumeVideoSurfaceOnNextFrame = true;
                    }
                    var state = _mediaPlayer.PlaybackSession.PlaybackState;
                    if (state is not MediaPlaybackState.Playing)
                    {
                        _mediaPlayer.Play();
                    }
                    if (_videoAudioDevice is not null)
                    {
                        // 在备用音频设备上播放：看看默认设备是否已恢复，恢复了就搬回去
                        _ = TryRecoverVideoAudioOutputAsync(defaultDeviceChanged: false);
                    }
                }
            }
        }
        catch { }
    }


    /// <summary>
    /// 插拔存储设备后重新检查背景文件夹：拔掉时换成默认背景图，插回来时恢复原来那张；与文件夹无关的插拔不会有变化。
    /// </summary>
    private void OnRemovableStorageDeviceChanged(object _, RemovableStorageDeviceChangedMessage message)
    {
        try
        {
            if (!BackgroundService.IsFolderBackground(CurrentGameId))
            {
                return;
            }
            if (IsMainWindowShowing())
            {
                _ = UpdateBackgroundAsync();
            }
            else
            {
                // 窗口隐藏时不能更新，否则视频背景会在后台播起来
                _checkFolderBackgroundOnActivate = true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Check background folder after storage device changed");
        }
    }


    /// <summary>
    /// 响应用户修改视频背景音量设置。
    /// </summary>
    private void OnVideoBgVolumeChanged(object _, VideoBgVolumeChangedMessage message)
    {
        try
        {
            // 备用音频设备上保持音量 0，回到默认设备时会按设置重新取音量
            if (_mediaPlayer is not null && _videoAudioDevice is null)
            {
                _mediaPlayer.Volume = message.Volume / 100d;
            }
        }
        catch { }
    }



    private bool _vp9DecoderSuggested;


    /// <summary>
    /// 向用户建议安装微软官方 VP9 扩展（仅提示一次）。
    /// 该扩展可提供更优的解码性能（降低 CPU 占用）。
    /// </summary>
    private void SuggestToInstallVP9Decoder()
    {
        if (!_vp9DecoderSuggested)
        {
            InAppToast.MainWindow?.ShowWithButton(InfoBarSeverity.Warning, null, Lang.ItIsRecommendedToInstallTheVP9VideoExtensionsToReduceCPUUsage, Lang.Common_Download, async () => await Launcher.LaunchUriAsync(new("https://apps.microsoft.com/detail/9n4d0msmp0pt")));
            _vp9DecoderSuggested = true;
        }
    }


}
