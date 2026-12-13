using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Core.Gacha;
using Starward.Features.GameLauncher;
using Starward.Features.Overlay;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;


namespace Starward.Features.Gacha;


/// <summary>
/// 「更新抽卡记录」快捷键：取最近在前台的游戏，从它的网页缓存读抽卡链接做增量更新，相当于点抽卡记录页的「更新」。
/// 结果显示在游戏画面上的提示窗里；主窗口开着该游戏的抽卡页时，更新完通知它刷新。
/// </summary>
internal sealed class GachaLogHotkeyService
{

    private static readonly ILogger<GachaLogHotkeyService> _logger = AppConfig.GetLogger<GachaLogHotkeyService>();

    private static GachaLogHotkeyInfoWindow? _infoWindow;

    // 下面两个字段只在 UI 线程读写：热键消息和各个 await 的续体都回到托盘窗口所在的 UI 线程
    private static bool _isUpdating;

    private static nint _gameWindow;


    private GachaLogHotkeyService() { }



    /// <summary>
    /// 快捷键入口。须在 UI 线程调用；上一次还没完成时只把提示窗重新亮出来，不重复请求。
    /// </summary>
    public static async void Update()
    {
        if (_isUpdating)
        {
            _infoWindow?.Reveal(_gameWindow);
            return;
        }
        _isUpdating = true;
        try
        {
            await UpdateInternalAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Update gacha log by hotkey");
            ShowState(GachaLogHotkeyInfoState.Error, Lang.GachaLogHotkey_UpdateFailed, Lang.ScreenCaptureInfoWindow_CheckTheLogForMoreInformation);
        }
        finally
        {
            _isUpdating = false;
        }
    }



    /// <summary>
    /// 选游戏、找链接、拉取并汇总结果。原神额外尝试千星奇域颂愿：两种记录页的链接都在同一份网页缓存里，
    /// 分不出玩家刚打开的是哪一个，就都试一次，各自有效就各自更新。
    /// </summary>
    private static async Task UpdateInternalAsync()
    {
        RunningGame? game = RunningGameService.GetLatestActiveGame();
        if (game is null)
        {
            // 关掉「仅游戏运行时生效」后，没有游戏时也能按到这里
            _logger.LogInformation("Gacha log hotkey pressed but no running game is tracked.");
            _gameWindow = 0;
            ShowState(GachaLogHotkeyInfoState.Error, Lang.GachaLogHotkey_UpdateFailed, Lang.GachaLogHotkey_NoRunningGame);
            return;
        }
        _gameWindow = game.WindowHandle;
        GameBiz gameBiz = game.GameBiz;
        GachaLogService? service = gameBiz.Game switch
        {
            GameBiz.hk4e => AppConfig.GetService<GenshinGachaService>(),
            GameBiz.hkrpg => AppConfig.GetService<StarRailGachaService>(),
            GameBiz.nap => AppConfig.GetService<ZZZGachaService>(),
            _ => null,
        };
        if (service is null)
        {
            _logger.LogInformation("Gacha log hotkey does not support {GameBiz}.", gameBiz);
            ShowState(GachaLogHotkeyInfoState.Error, Lang.GachaLogHotkey_UpdateFailed, Lang.GachaLogHotkey_GameNotSupported);
            return;
        }
        string? installPath = GetInstallPath(game);
        if (installPath is null)
        {
            _logger.LogWarning("Gacha log hotkey cannot find the install path of {GameBiz}.", gameBiz);
            ShowState(GachaLogHotkeyInfoState.Error, Lang.GachaLogHotkey_UpdateFailed, Lang.GachaLogPage_GameNotInstalled);
            return;
        }

        ShowState(GachaLogHotkeyInfoState.Working, Lang.HotkeySetting_UpdateGachaLog, Lang.GachaLogPage_ValidatingGachaUrl);
        string lang = CultureInfo.CurrentUICulture.Name;
        var lines = new List<string>();
        var updated = new List<(GameBiz Game, long Uid)>();
        Exception? error = null;

        try
        {
            string? url = await service.GetValidatedGachaLogUrlFromWebCacheAsync(gameBiz, installPath);
            if (url is not null)
            {
                // 同页面「更新」：有效 authkey 时按 UID 缓存链接，之后可用「更新 (保存的 URL)」
                await service.GetUidFromGachaLogUrl(url);
                var progress = new ProgressCapture(UpdateMessage);
                long uid = await service.GetGachaLogAsync(url, false, lang, progress);
                progress.Stop();
                lines.Add(progress.Last ?? "");
                // 抽卡页按游戏（不分区服）收消息，见 GachaLogPage.OnGachaLogImported
                updated.Add((new GameBiz(gameBiz.Game), uid));
                _logger.LogInformation("Gacha log of {GameBiz} updated by hotkey, uid {Uid}: {Result}", gameBiz, uid, progress.Last);
            }
        }
        catch (Exception ex) when (ex is GachaApiException or HttpRequestException)
        {
            _logger.LogWarning(ex, "Update gacha log of {GameBiz} by hotkey failed.", gameBiz);
            error = ex;
        }

        if (gameBiz.Game == GameBiz.hk4e)
        {
            try
            {
                var beyondService = AppConfig.GetService<GenshinBeyondGachaService>();
                string? url = await beyondService.GetValidatedGachaLogUrlFromWebCacheAsync(gameBiz, installPath);
                if (url is not null)
                {
                    await beyondService.GetUidFromGachaLogUrl(url);
                    var progress = new ProgressCapture(UpdateMessage);
                    long uid = await beyondService.GetGachaLogAsync(url, false, lang, progress);
                    progress.Stop();
                    lines.Add($"{Lang.GenshinBeyondGachaPage_MiliastraWonderlandOde} · {progress.Last}");
                    updated.Add((new GameBiz("hk4eugc"), uid));
                    _logger.LogInformation("Beyond gacha log of {GameBiz} updated by hotkey, uid {Uid}: {Result}", gameBiz, uid, progress.Last);
                }
            }
            catch (Exception ex) when (ex is GachaApiException or HttpRequestException)
            {
                // 大多是很久以前打开过的颂愿记录页留下的过期链接，普通祈愿没出错时不打扰
                _logger.LogInformation(ex, "Update beyond gacha log of {GameBiz} by hotkey failed.", gameBiz);
                error ??= ex;
            }
        }

        if (updated.Count > 0)
        {
            long shownUid = updated.Find(x => x.Uid > 0).Uid;
            // 近 6 个月无记录时 UID 为 0，标题不写成「Uid 0」
            string title = shownUid > 0 ? $"Uid {shownUid}" : Lang.HotkeySetting_UpdateGachaLog;
            ShowState(GachaLogHotkeyInfoState.Success, title, string.Join('\n', lines));
            var refreshed = updated.FindAll(x => x.Uid > 0);
            if (refreshed.Count > 0)
            {
                WeakReferenceMessenger.Default.Send(new GachaLogImportedMessage(refreshed));
            }
        }
        else if (error is not null)
        {
            var feedback = MiHoYoApiErrorFeedbackFactory.Create(error, MiHoYoApiContext.GachaLog);
            // 链接失效这类反馈只有说明（标题为空），标题行补上「更新失败」
            string title = string.IsNullOrWhiteSpace(feedback.Title) ? Lang.GachaLogHotkey_UpdateFailed : feedback.Title;
            ShowState(GachaLogHotkeyInfoState.Error, title, feedback.Message);
        }
        else
        {
            _logger.LogInformation("No gacha log URL found in the web cache of {GameBiz}.", gameBiz);
            ShowState(GachaLogHotkeyInfoState.Error, Lang.GachaLogHotkey_UpdateFailed, Lang.GachaLogPage_CannotFindURL);
        }
    }



    /// <summary>
    /// 取读网页缓存用的游戏安装目录。优先用正在运行的 exe 所在目录：同一游戏装了多份时，设置里记的路径未必是这次运行的那份。
    /// </summary>
    /// <param name="game">运行中的游戏。</param>
    /// <returns>含网页缓存的安装目录；都找不到时退回设置里的安装目录，仍不存在则返回 <see langword="null"/>。</returns>
    private static string? GetInstallPath(RunningGame game)
    {
        string? exeFolder = Path.GetDirectoryName(GameLauncherService.TryGetProcessImagePath(game.Process));
        // 云游戏登记的是云游戏客户端，它的目录里没有网页缓存
        if (!string.IsNullOrWhiteSpace(exeFolder) && Directory.Exists(GachaLogClient.GetWebCachesFolderPath(game.GameBiz, exeFolder)))
        {
            return exeFolder;
        }
        string? path = GameLauncherService.GetGameInstallPath(game.GameBiz);
        return Directory.Exists(path) ? path : null;
    }



    /// <summary>
    /// 显示提示窗；窗口滑出隐藏后不关闭，下次直接复用。
    /// </summary>
    /// <param name="state">状态。</param>
    /// <param name="title">标题。</param>
    /// <param name="message">说明。</param>
    private static void ShowState(GachaLogHotkeyInfoState state, string title, string? message)
    {
        if (_infoWindow?.AppWindow is null)
        {
            _infoWindow = new GachaLogHotkeyInfoWindow();
        }
        _infoWindow.ShowState(_gameWindow, state, title, message);
    }


    private static void UpdateMessage(string message)
    {
        _infoWindow?.UpdateMessage(message);
    }



    /// <summary>
    /// 把拉取进度转给提示窗，并记下最后一条（即「获取 N 条记录，新增 M 条记录」）。
    /// 不用 <see cref="Progress{T}"/>：它异步投递，最后一条可能在拉取结束后才到，盖掉最终结果。
    /// </summary>
    private sealed class ProgressCapture(Action<string> onReport) : IProgress<string>
    {

        private bool _stopped;

        public string? Last { get; private set; }

        public void Report(string value)
        {
            if (_stopped)
            {
                return;
            }
            Last = value;
            onReport(value);
        }

        public void Stop() => _stopped = true;

    }


}
