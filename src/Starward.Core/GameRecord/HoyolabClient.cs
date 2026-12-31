using Starward.Core.GameRecord.BH3.DailyNote;
using Starward.Core.GameRecord.Genshin.ActivityCalendar;
using Starward.Core.GameRecord.Genshin.DailyNote;
using Starward.Core.GameRecord.Genshin.ImaginariumTheater;
using Starward.Core.GameRecord.Genshin.SpiralAbyss;
using Starward.Core.GameRecord.Genshin.StygianOnslaught;
using Starward.Core.GameRecord.Genshin.TravelersDiary;
using Starward.Core.GameRecord.Hyg;
using Starward.Core.GameRecord.StarRail.ActivityCalendar;
using Starward.Core.GameRecord.StarRail.ApocalypticShadow;
using Starward.Core.GameRecord.StarRail.ChallengePeak;
using Starward.Core.GameRecord.StarRail.DailyNote;
using Starward.Core.GameRecord.StarRail.ForgottenHall;
using Starward.Core.GameRecord.StarRail.PureFiction;
using Starward.Core.GameRecord.StarRail.SimulatedUniverse;
using Starward.Core.GameRecord.SignIn;
using Starward.Core.GameRecord.StarRail.TrailblazeCalendar;
using Starward.Core.GameRecord.ZZZ.ActivityCalendar;
using Starward.Core.GameRecord.ZZZ.DailyNote;
using Starward.Core.GameRecord.ZZZ.DeadlyAssault;
using Starward.Core.GameRecord.ZZZ.GachaRecord;
using Starward.Core.GameRecord.ZZZ.GachaStat;
using Starward.Core.GameRecord.ZZZ.InterKnotReport;
using Starward.Core.GameRecord.ZZZ.ShiyuDefense;
using Starward.Core.GameRecord.ZZZ.ThresholdSimulation;
using Starward.Core.GameRecord.ZZZ.UpgradeGuide;
using System.Text.Json;

namespace Starward.Core.GameRecord;

public class HoyolabClient : GameRecordClient
{


    public override string UAContent => $"Mozilla/5.0 (Linux; Android 13; Pixel 5 Build/TQ3A.230901.001; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/118.0.0.0 Mobile Safari/537.36 miHoYoBBSOversea/{AppVersion}";

    public override string AppVersion => "3.13.0";

    protected override string ApiSalt => "okr4obncj8bw5a65hbnn5oo6ixjc3l9w";

    protected override string ApiSalt2 => "h4c1d6ywfq5bsbnbhm1bzq7bxzzv6srt";

    protected override string ActOrigin => "https://act.hoyolab.com";

    protected override string XRequestedWithValue => com_mihoyo_hoyolab;




    private string language;

    private readonly AsyncLocal<string?> _languageOverride = new();

    /// <summary>
    /// 请求 HoYoLAB 时使用的语言，没有设置过时为英文。设置后影响之后的全部请求；<see cref="UseLanguage"/> 的作用域内以它指定的为准。
    /// </summary>
    public string Language { get => _languageOverride.Value ?? LanguageUtil.FilterLanguage(language); set => language = LanguageUtil.FilterLanguage(value); }


    /// <summary>
    /// 让当前异步流的请求改用指定语言。<see cref="Language"/> 由界面和多个后台任务共用，
    /// 后台任务直接改它会影响其他正在进行的请求，也可能中途被别处改掉。
    /// </summary>
    /// <param name="lang">语言代码，按 <see cref="LanguageUtil.FilterLanguage"/> 规范化。</param>
    /// <returns>结束时恢复原来语言的作用域。</returns>
    public IDisposable UseLanguage(string lang)
    {
        string? previous = _languageOverride.Value;
        _languageOverride.Value = LanguageUtil.FilterLanguage(lang);
        return new LanguageScope(this, previous);
    }


    /// <summary>
    /// 结束 <see cref="UseLanguage"/> 的作用域。
    /// </summary>
    private sealed class LanguageScope(HoyolabClient owner, string? previous) : IDisposable
    {
        public void Dispose() => owner._languageOverride.Value = previous;
    }



    public HoyolabClient(HttpClient? httpClient = null) : base(httpClient)
    {

    }




    protected override string RpcLanguage => Language;


    protected override Task<T> CommonSendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        request.Headers.TryAddWithoutValidation(x_rpc_language, Language);
        request.Headers.TryAddWithoutValidation(x_rpc_lang, Language);
        return base.CommonSendAsync<T>(request, cancellationToken);
    }





    /// <summary>
    /// 米游社账号信息
    /// </summary>
    /// <param name="cookie"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentNullException"></exception>
    public override async Task<GameRecordUser> GetGameRecordUserAsync(string cookie, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            throw new ArgumentNullException(nameof(cookie));
        }
        var request = new HttpRequestMessage(HttpMethod.Get, "https://bbs-api-os.hoyolab.com/community/user/wapi/getUserFullInfo");
        request.Headers.Add(Cookie, cookie);
        request.Headers.Add(Referer, "https://act.hoyolab.com/");
        request.Headers.Add(x_rpc_app_version, AppVersion);
        request.Headers.Add(x_rpc_device_id, DeviceId);
        request.Headers.Add(x_rpc_client_type, "5");
        var data = await CommonSendAsync<GameRecordUserWrapper>(request, cancellationToken);
        data.User.IsHoyolab = true;
        data.User.Cookie = cookie;
        return data.User;
    }




    /// <summary>
    /// HoYoLAB 签到请求头：绝区零专用主机需 x-rpc-signgame 与 Origin；语言由 CommonSendAsync 统一附加。
    /// </summary>
    /// <param name="request">待发送的 HTTP 请求。</param>
    /// <param name="config">签到活动配置（提供 signgame / origin）。</param>
    /// <param name="signData">保留参数（OS 侧与 home/数据接口共用相同请求头）。</param>
    protected override void AddSignInPlatformHeaders(HttpRequestMessage request, SignInActivityConfig config, bool signData)
    {
        request.Headers.Add(Referer, "https://act.hoyolab.com/");
        // 官方签到页与多数自动签到工具对 ZZZ 会带 x-rpc-signgame；其它游戏 SignGame 亦无害
        request.Headers.Add("x-rpc-signgame", config.SignGame);
        // 绝区零专用主机用 config.Origin；其它游戏默认 act.hoyolab.com（CommonSendAsync 也会补齐）
        request.Headers.TryAddWithoutValidation(Origin, string.IsNullOrEmpty(config.Origin) ? ActOrigin : config.Origin);
        request.Headers.TryAddWithoutValidation(X_Request_With, XRequestedWithValue);
        request.Headers.Add(x_rpc_app_version, AppVersion);
        request.Headers.Add(x_rpc_client_type, "5");
        request.Headers.Add(x_rpc_device_id, DeviceId);
        request.Headers.Add(x_rpc_device_fp, DeviceFp);
    }



    /// <summary>
    /// 所有游戏账号
    /// </summary>
    /// <param name="cookie"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<List<GameRecordRole>> GetAllGameRolesAsync(string cookie, CancellationToken cancellationToken = default)
    {
        Lock @lock = new();
        var list = new List<GameRecordRole>();
        await Parallel.ForEachAsync([GameBiz.bh3_global, GameBiz.hk4e_global, GameBiz.hkrpg_global, GameBiz.nap_global, GameBiz.hyg_global], cancellationToken, async (GameBiz gameBiz, CancellationToken token) =>
        {
            var roles = await GetGameRolesAsync(cookie, gameBiz, token);
            if (roles.Count > 0)
            {
                lock (@lock)
                {
                    list.AddRange(roles);
                }
            }
        });
        return list;
    }



    /// <summary>
    /// 获取游戏账号信息
    /// </summary>
    /// <param name="cookie"></param>
    /// <param name="gameBiz"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<List<GameRecordRole>> GetGameRolesAsync(string cookie, GameBiz gameBiz, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            throw new ArgumentNullException(nameof(cookie));
        }
        string url = $"https://api-account-os.hoyolab.com/binding/api/getUserGameRolesByCookieToken?game_biz={gameBiz}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, cookie);
        request.Headers.Add(X_Request_With, com_mihoyo_hoyolab);
        request.Headers.Add(Referer, "https://act.hoyolab.com");
        var data = await CommonSendAsync<GameRecordRoleWrapper>(request, cancellationToken);
        if (data.List is not null)
        {
            foreach (var item in data.List)
            {
                item.Cookie = cookie;
                try
                {
                    item.HeadIcon = await GetGameRoleHeadIconAsync(item, cancellationToken);
                }
                catch (miHoYoApiException) { }

            }
        }
        return data.List ?? new List<GameRecordRole>();
    }



    /// <summary>
    /// 获取游戏账号头像
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    protected override async Task<string> GetGameRoleHeadIconAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        if (role.GameBiz is GameBiz.hyg_global)
        {
            try
            {
                return (await GetHygBasicInfoAsync(role, cancellationToken)).Avatar ?? "";
            }
            catch (Exception)
            {
                // 头像拉取失败不能炸掉角色列表（GetGameRolesAsync 只吞 miHoYoApiException）
                return "";
            }
        }
        string url = role.GameBiz switch
        {
            GameBiz.bh3_global => $"https://bbs-api-os.hoyolab.com/game_record/app/honkai3rd/api/index?server={role.Region}&role_id={role.Uid}",
            GameBiz.hk4e_global => $"https://sg-public-api.hoyolab.com/event/game_record/app/genshin/api/index?avatar_list_type=1&server={role.Region}&role_id={role.Uid}",
            GameBiz.hkrpg_global => $"https://sg-public-api.hoyolab.com/event/game_record/app/hkrpg/api/index?server={role.Region}&role_id={role.Uid}",
            GameBiz.nap_global => $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/index?server={role.Region}&role_id={role.Uid}",
            _ => throw new ArgumentOutOfRangeException($"Unsupport GameBiz: {role.GameBiz}"),
        };
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (role.GameBiz is GameBiz.nap_global)
        {
            AddZZZGameRecordH5Headers(request, role, url);
        }
        else
        {
            AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        }
        var gameRecordIndex = await CommonSendAsync<GameRecordIndex>(request, cancellationToken);
        return gameRecordIndex.HeadIcon;
    }



    /// <summary>
    /// 获取设备指纹信息
    /// </summary>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<string> GetDeviceFpAsync(CancellationToken cancellationToken = default)
    {
        return await Task.FromResult(DeviceFp);
    }


    #region Hyg 星球名片


    /// <summary>
    /// 星布谷地战绩接口的 OS 根地址：取自官方国际服战绩页（act.hoyolab.com/app/hyg-game-record）脚本，
    /// 是 sg-act-public-api 而非其它游戏 OS 战绩常用的 sg-public-api。
    /// </summary>
    private const string HygGameRecordBaseUrl = "https://sg-act-public-api.hoyolab.com/event/game_record_hyg";


    /// <summary>
    /// 星布谷地角色基础信息（主机见 <see cref="HygGameRecordBaseUrl"/>）。
    /// </summary>
    public override async Task<HygRoleBasicInfo> GetHygBasicInfoAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"{HygGameRecordBaseUrl}/api/hyg/role/basicInfo?uid={role.Uid}&region={role.Region}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddHygGameRecordH5Headers(request, role);
        return await CommonSendAsync<HygRoleBasicInfo>(request, cancellationToken);
    }


    #endregion




    #region BH3


    /// <summary>
    /// 崩坏3实时便笺
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<BH3DailyNote> GetBH3DailyNoteAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"https://bbs-api-os.hoyolab.com/game_record/app/honkai3rd/api/note?server={role.Region}&role_id={role.Uid}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        return await CommonSendAsync<BH3DailyNote>(request, cancellationToken);
    }



    #endregion




    #region Genshin


    /// <summary>
    /// 获取原神账号信息
    /// </summary>
    /// <param name="cookie"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>

    public override async Task<List<GameRecordRole>> GetGenshinGameRolesAsync(string cookie, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            throw new ArgumentNullException(nameof(cookie));
        }
        const string url = "https://api-account-os.hoyolab.com/binding/api/getUserGameRolesByCookieToken?game_biz=hk4e_global";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, cookie);
        request.Headers.Add(X_Request_With, com_mihoyo_hoyolab);
        request.Headers.Add(Referer, "https://act.hoyolab.com");
        var data = await CommonSendAsync<GameRecordRoleWrapper>(request, cancellationToken);
        data.List?.ForEach(x => x.Cookie = cookie);
        return data.List ?? new List<GameRecordRole>();
    }


    /// <summary>
    /// 深境螺旋
    /// </summary>
    /// <param name="role"></param>
    /// <param name="schedule">1当期，2上期</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<SpiralAbyssInfo> GetSpiralAbyssInfoAsync(GameRecordRole role, int schedule, CancellationToken cancellationToken = default)
    {
        var url = $"https://bbs-api-os.hoyolab.com/game_record/app/genshin/api/spiralAbyss?role_id={role.Uid}&server={role.Region}&schedule_type={schedule}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        var data = await CommonSendAsync<SpiralAbyssInfo>(request, cancellationToken);
        data.Uid = role.Uid;
        return data;
    }


    /// <summary>
    /// 旅行札记总览
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month">0 当前月</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>

    public override async Task<TravelersDiarySummary> GetTravelsDiarySummaryAsync(GameRecordRole role, int month = 0, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-hk4e-api.hoyolab.com/event/ysledgeros/month_info?month={month}&region={role.Region}&uid={role.Uid}&lang={Language}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, role.Cookie);
        request.Headers.Add(Referer, "https://act.hoyolab.com/");
        request.Headers.Add(X_Request_With, com_mihoyo_hoyolab);
        return await CommonSendAsync<TravelersDiarySummary>(request, cancellationToken);
    }


    /// <summary>
    /// 旅行札记收入详情
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month"></param>
    /// <param name="type">1原石，2摩拉</param>
    /// <param name="page">从1开始</param>
    /// <param name="limit">最大100</param>
    /// <param name="cancellationToken"></param>
    /// <returns>返回一页收入记录</returns>
    public override async Task<TravelersDiaryDetail> GetTravelsDiaryDetailByPageAsync(GameRecordRole role, int month, int type, int page, int limit = 100, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-hk4e-api.hoyolab.com/event/ysledgeros/month_detail?month={month}&current_page={page}&type={type}&region={role.Region}&uid={role.Uid}&lang={Language}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, role.Cookie);
        request.Headers.Add(Referer, "https://act.hoyolab.com/");
        request.Headers.Add(X_Request_With, com_mihoyo_hoyolab);
        var data = await CommonSendAsync<TravelersDiaryDetail>(request, cancellationToken);
        foreach (var item in data.List)
        {
            item.Type = type;
        }
        return data;
    }


    /// <summary>
    /// 旅行札记收入详情
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month"></param>
    /// <param name="type">1原石，2摩拉</param>
    /// <param name="limit">最大100</param>
    /// <param name="cancellationToken"></param>
    /// <returns>返回该月所有收入记录</returns>
    public override async Task<TravelersDiaryDetail> GetTravelsDiaryDetailAsync(GameRecordRole role, int month, int type, int limit = 100, CancellationToken cancellationToken = default)
    {
        var data = await GetTravelsDiaryDetailByPageAsync(role, month, type, 1, limit, cancellationToken);
        if (data.List.Count < limit)
        {
            return data;
        }
        for (int i = 2; ; i++)
        {
            var addData = await GetTravelsDiaryDetailByPageAsync(role, month, type, i, limit, cancellationToken);
            data.List.AddRange(addData.List);
            if (addData.List.Count < limit)
            {
                break;
            }
        }
        return data;
    }



    /// <summary>
    /// 幻想真境剧诗
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<List<ImaginariumTheaterInfo>> GetImaginariumTheaterInfosAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        var url = $"https://bbs-api-os.hoyolab.com/game_record/app/genshin/api/role_combat?server={role.Region}&role_id={role.Uid}&need_detail=true";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        var warpper = await CommonSendAsync<ImaginariumTheaterWarpper>(request, cancellationToken);
        foreach (var item in warpper.Data)
        {
            item.Uid = role.Uid;
            item.ScheduleId = item.Schedule.ScheduleId;
            item.StartTime = item.Schedule.StartDateTime;
            item.EndTime = item.Schedule.EndDateTime;
            item.DifficultyId = item.Stat.DifficultyId;
            item.MaxRoundId = item.Stat.MaxRoundId + item.Stat.TarotFinishedCnt;
            item.Heraldry = item.Stat.Heraldry;
            item.MedalNum = item.Stat.GetMedalRoundList.Count(x => x == 1);
        }
        return warpper.Data;
    }



    /// <summary>
    /// 幽境危战
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<List<StygianOnslaughtInfo>> GetStygianOnslaughtInfosAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        var url = $"https://bbs-api-os.hoyolab.com/game_record/app/genshin/api/hard_challenge?server={role.Region}&role_id={role.Uid}&need_detail=true";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        var warpper = await CommonSendAsync<StygianOnslaughtWrapper>(request, cancellationToken);
        foreach (var item in warpper.Data)
        {
            item.Uid = role.Uid;
            item.ScheduleId = item.Schedule.ScheduleId;
            item.StartDateTime = item.Schedule.StartDateTime;
            item.EndDateTime = item.Schedule.EndDateTime;
            item.Difficulty = item.SinglePlayer.Best?.Difficulty ?? 0;
            item.Second = item.SinglePlayer.Best?.Seconds ?? 0;
        }
        return warpper.Data;
    }



    /// <summary>
    /// 原神每日便笺
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="NotImplementedException"></exception>
    public override async Task<GenshinDailyNote> GetGenshinDailyNoteAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record/app/genshin/api/dailyNote?server={role.Region}&role_id={role.Uid}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        return await CommonSendAsync<GenshinDailyNote>(request, cancellationToken);
    }



    /// <summary>
    /// 原神活动日历。地址按国服路径套 HoYoLAB 战绩主机，未抓包核对。
    /// </summary>
    /// <param name="role">原神角色。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>活动日历。</returns>
    public override async Task<GenshinActivityCalendar> GetGenshinActivityCalendarAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        const string url = "https://sg-public-api.hoyolab.com/event/game_record/app/genshin/api/act_calendar";
        var request = CreateGenshinActivityCalendarRequest(role, url, "https://act.hoyolab.com/");
        return await CommonSendAsync<GenshinActivityCalendar>(request, cancellationToken);
    }



    #endregion




    #region StarRail


    /// <summary>
    /// 获取星穹铁道账号信息
    /// </summary>
    /// <param name="cookie"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentNullException">输入的 <c>cookie</c> 为空</exception>

    public override async Task<List<GameRecordRole>> GetStarRailGameRolesAsync(string cookie, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            throw new ArgumentNullException(nameof(cookie));
        }
        const string url = "https://api-account-os.hoyolab.com/binding/api/getUserGameRolesByCookieToken?game_biz=hkrpg_global";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, cookie);
        request.Headers.Add(X_Request_With, com_mihoyo_hoyolab);
        request.Headers.Add(Referer, "https://act.hoyolab.com");
        var data = await CommonSendAsync<GameRecordRoleWrapper>(request, cancellationToken);
        data.List?.ForEach(x => x.Cookie = cookie);
        return data.List ?? new List<GameRecordRole>();
    }


    /// <summary>
    /// 忘却之庭
    /// </summary>
    /// <param name="role"></param>
    /// <param name="schedule">1当期，2上期</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<ForgottenHallInfo> GetForgottenHallInfoAsync(GameRecordRole role, int schedule, CancellationToken cancellationToken = default)
    {
        var url = $"https://bbs-api-os.hoyolab.com/game_record/app/hkrpg/api/challenge?server={role.Region}&role_id={role.Uid}&schedule_type={schedule}&need_all=true";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        var data = await CommonSendAsync<ForgottenHallInfo>(request, cancellationToken);
        data.Uid = role.Uid;
        return data;
    }


    /// <summary>
    /// 虚构叙事
    /// </summary>
    /// <param name="role"></param>
    /// <param name="schedule">1当期，2上期</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<PureFictionInfo> GetPureFictionInfoAsync(GameRecordRole role, int schedule, CancellationToken cancellationToken = default)
    {
        var url = $"https://bbs-api-os.hoyolab.com/game_record/app/hkrpg/api/challenge_story?schedule_type={schedule}&server={role.Region}&role_id={role.Uid}&isPrev=1&need_all=true";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        var data = await CommonSendAsync<PureFictionInfo>(request, cancellationToken);
        data.Uid = role.Uid;
        if (data.Metas?.Count > 0)
        {
            if (schedule == 1)
            {
                data.ScheduleId = data.Metas[0].ScheduleId;
                data.BeginTime = data.Metas[0].BeginTime;
                data.EndTime = data.Metas[0].EndTime;
            }
            if (schedule == 2 && data.Metas.Count > 1)
            {
                data.ScheduleId = data.Metas[1].ScheduleId;
                data.BeginTime = data.Metas[1].BeginTime;
                data.EndTime = data.Metas[1].EndTime;
            }
        }
        return data;
    }


    /// <summary>
    /// 末日幻影
    /// </summary>
    /// <param name="role"></param>
    /// <param name="schedule">1当期，2上期</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<ApocalypticShadowInfo> GetApocalypticShadowInfoAsync(GameRecordRole role, int schedule, CancellationToken cancellationToken = default)
    {
        var url = $"https://bbs-api-os.hoyolab.com/game_record/app/hkrpg/api/challenge_boss?schedule_type={schedule}&server={role.Region}&role_id={role.Uid}&isPrev=1&need_all=true";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        var data = await CommonSendAsync<ApocalypticShadowInfo>(request, cancellationToken);
        data.Uid = role.Uid;
        if (data.Metas?.Count > 0)
        {
            if (schedule == 1)
            {
                data.ScheduleId = data.Metas[0].ScheduleId;
                data.BeginTime = data.Metas[0].BeginTime;
                data.EndTime = data.Metas[0].EndTime;
                data.UpperBossIcon = data.Metas[0].UpperBoss.Icon;
                data.LowerBossIcon = data.Metas[0].LowerBoss.Icon;
                data.TierceBossIcon = data.Metas[0].TierceBoss?.Icon;
            }
            if (schedule == 2 && data.Metas.Count > 1)
            {
                data.ScheduleId = data.Metas[1].ScheduleId;
                data.BeginTime = data.Metas[1].BeginTime;
                data.EndTime = data.Metas[1].EndTime;
                data.UpperBossIcon = data.Metas[1].UpperBoss.Icon;
                data.LowerBossIcon = data.Metas[1].LowerBoss.Icon;
                data.TierceBossIcon = data.Metas[1].TierceBoss?.Icon;
            }
        }
        return data;
    }


    /// <summary>
    /// 模拟宇宙
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<SimulatedUniverseInfo> GetSimulatedUniverseInfoAsync(GameRecordRole role, bool detail = false, CancellationToken cancellationToken = default)
    {
        var url = $"https://bbs-api-os.hoyolab.com/game_record/app/hkrpg/api/rogue?server={role.Region}&role_id={role.Uid}&schedule_type=3&need_detail={detail.ToString().ToLower()}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        var data = await CommonSendAsync<SimulatedUniverseInfo>(request, cancellationToken);
        return data;
    }


    /// <summary>
    /// 开拓月历总结
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month">还不清楚规律，可能是 202304</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<TrailblazeCalendarSummary> GetTrailblazeCalendarSummaryAsync(GameRecordRole role, string month = "", CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-public-api.hoyolab.com/event/srledger/month_info?lang={Language}&uid={role.Uid}&region={role.Region}&month={month}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, role.Cookie);
        request.Headers.Add(Referer, "https://act.hoyolab.com/");
        request.Headers.Add(X_Request_With, com_mihoyo_hoyolab);
        return await CommonSendAsync<TrailblazeCalendarSummary>(request, cancellationToken);
    }


    /// <summary>
    /// 开拓月历收入详情
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month">202304</param>
    /// <param name="type">1 星琼 2 星轨票</param>
    /// <param name="page">从1开始</param>
    /// <param name="page_size">最大100</param>
    /// <param name="cancellationToken"></param>
    /// <returns>返回一页收入记录</returns>
    public override async Task<TrailblazeCalendarDetail> GetTrailblazeCalendarDetailByPageAsync(GameRecordRole role, string month, int type, int page, int page_size = 100, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-public-api.hoyolab.com/event/srledger/month_detail?lang={Language}&uid={role.Uid}&region={role.Region}&month={month}&type={type}&current_page={page}&page_size={page_size}&total=0 ";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, role.Cookie);
        request.Headers.Add(Referer, "https://act.hoyolab.com/");
        request.Headers.Add(X_Request_With, com_mihoyo_hoyolab);
        var data = await CommonSendAsync<TrailblazeCalendarDetail>(request, cancellationToken);
        foreach (var item in data.List)
        {
            item.Type = type;
        }
        return data;
    }


    /// <summary>
    /// 开拓月历收入详情
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month">202304</param>
    /// <param name="type">1 星琼 2 星轨票</param>
    /// <param name="page_size">最大100</param>
    /// <param name="cancellationToken"></param>
    /// <returns>返回该月所有收入记录</returns>
    public override async Task<TrailblazeCalendarDetail> GetTrailblazeCalendarDetailAsync(GameRecordRole role, string month, int type, int page_size = 100, CancellationToken cancellationToken = default)
    {
        page_size = Math.Clamp(page_size, 20, 100);
        var data = await GetTrailblazeCalendarDetailByPageAsync(role, month, type, 1, page_size, cancellationToken);
        if (data.List.Count < page_size)
        {
            return data;
        }
        for (int i = 2; ; i++)
        {
            var addData = await GetTrailblazeCalendarDetailByPageAsync(role, month, type, i, page_size, cancellationToken);
            data.List.AddRange(addData.List);
            if (addData.List.Count < page_size)
            {
                break;
            }
        }
        return data;
    }



    /// <summary>
    /// 星穹铁道实时便笺
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="NotImplementedException"></exception>
    public override async Task<StarRailDailyNote> GetStarRailDailyNoteAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record/app/hkrpg/api/note?server={role.Region}&role_id={role.Uid}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        return await CommonSendAsync<StarRailDailyNote>(request, cancellationToken);
    }



    /// <summary>
    /// 星穹铁道异相仲裁
    /// </summary>
    /// <param name="role"></param>
    /// <param name="scheduleType">1 当期，3 最近三期</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<ChallengePeakData> GetStarRailChallengePeakDataAsync(GameRecordRole role, int scheduleType, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record/app/hkrpg/api/challenge_peak?server={role.Region}&role_id={role.Uid}&schedule_type={scheduleType}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        return await CommonSendAsync<ChallengePeakData>(request, cancellationToken);
    }


    /// <summary>
    /// 星穹铁道活动日历。地址按国服路径套 HoYoLAB 战绩主机，未抓包核对。
    /// </summary>
    /// <param name="role">星穹铁道角色。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>活动日历。</returns>
    public override async Task<StarRailActivityCalendar> GetStarRailActivityCalendarAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record/app/hkrpg/api/get_act_calender?server={role.Region}&role_id={role.Uid}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddGameRecordAppHeaders(request, role.Cookie, url, "https://act.hoyolab.com/");
        return await CommonSendAsync<StarRailActivityCalendar>(request, cancellationToken);
    }




    #endregion




    #region ZZZ


    /// <summary>
    /// 获取绝区零账号信息
    /// </summary>
    /// <param name="cookie"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<List<GameRecordRole>> GetZZZGameRolesAsync(string cookie, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            throw new ArgumentNullException(nameof(cookie));
        }
        var url = "https://api-account-os.hoyolab.com/binding/api/getUserGameRolesByCookieToken?game_biz=nap_global";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, cookie);
        request.Headers.Add(X_Request_With, com_mihoyo_hoyolab);
        request.Headers.Add(Referer, "https://act.hoyolab.com");
        var data = await CommonSendAsync<GameRecordRoleWrapper>(request, cancellationToken);
        data.List?.ForEach(x => x.Cookie = cookie);
        return data.List ?? new List<GameRecordRole>();
    }


    /// <summary>
    /// 绝区零抽卡记录
    /// </summary>
    /// <param name="role"></param>
    /// <param name="gachaType"></param>
    /// <param name="endId">首次请求不传</param>
    /// <param name="language"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<ZZZGachaRecordData> GetZZZGachaRecordAsync(GameRecordRole role, int gachaType, long? endId = null, string? language = null, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/gacha_record?uid={role.Uid}&region={role.Region}&gacha_type={gachaType}";
        long validEndId = endId.GetValueOrDefault();
        if (validEndId > 0)
        {
            url += $"&end_id={validEndId}";
        }
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<ZZZGachaRecordData>(request, cancellationToken);
    }


    /// <summary>
    /// 国际服当前无稳定的 stoken→webview_gacha authkey 社区实现（Snap.Hutao / UIGF 均标记不支持），故不提供。
    /// 国际服原神/星铁请继续使用游戏内网页缓存 URL；绝区零可走战绩 gacha_record 接口。
    /// </summary>
    /// <param name="role">未使用。</param>
    /// <param name="cancellationToken">未使用。</param>
    /// <returns>永不成功返回。</returns>
    /// <exception cref="NotSupportedException">始终抛出。</exception>
    public override Task<GameAuthKey> GenAuthKeyAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("Generating gacha authkey from HoYoLAB SToken is not supported.");
    }


    /// <summary>
    /// 式舆防卫战
    /// </summary>
    /// <param name="role"></param>
    /// <param name="schedule">1当期，2上期</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<ShiyuDefenseWrapper> GetShiyuDefenseInfoAsync(GameRecordRole role, int schedule, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/hadal_info_v2?schedule_type={schedule}&server={role.Region}&role_id={role.Uid}&need_all=true";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<ShiyuDefenseWrapper>(request, cancellationToken);
    }


    /// <summary>
    /// 危局强袭战
    /// </summary>
    /// <param name="role"></param>
    /// <param name="schedule">1当期，2上期</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<DeadlyAssaultInfo> GetDeadlyAssaultInfoAsync(GameRecordRole role, int schedule, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/hadal_mem_detail_v2?schedule_type={schedule}&region={role.Region}&uid={role.Uid}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<DeadlyAssaultInfo>(request, cancellationToken);
    }


    /// <summary>
    /// 绳网月报总结
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month">202409</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<InterKnotReportSummary> GetInterKnotReportSummaryAsync(GameRecordRole role, string month = "", CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-public-api.hoyolab.com/event/nap_ledger/month_info?uid={role.Uid}&region={role.Region}&month={month}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<InterKnotReportSummary>(request, cancellationToken);
    }

    /// <summary>
    /// 绳网月报收入详情
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month">202409</param>
    /// <param name="type"></param>
    /// <param name="page">从1开始</param>
    /// <param name="page_size">最大100</param>
    /// <param name="cancellationToken"></param>
    /// <returns>返回一页收入记录</returns>
    public override async Task<InterKnotReportDetail> GetInterKnotReportDetailByPageAsync(GameRecordRole role, string month, string type, int page, int page_size = 100, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-public-api.hoyolab.com/event/nap_ledger/month_detail?uid={role.Uid}&region={role.Region}&month={month}&type={type}&current_page={page}&page_size={page_size}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<InterKnotReportDetail>(request, cancellationToken);
    }


    /// <summary>
    /// 绳网月报收入详情
    /// </summary>
    /// <param name="role"></param>
    /// <param name="month">202409</param>
    /// <param name="type"></param>
    /// <param name="page_size">最大100</param>
    /// <param name="cancellationToken"></param>
    /// <returns>返回该月所有收入记录</returns>
    public override async Task<InterKnotReportDetail> GetInterKnotReportDetailAsync(GameRecordRole role, string month, string type, int page_size = 100, CancellationToken cancellationToken = default)
    {
        page_size = Math.Clamp(page_size, 20, 100);
        var data = await GetInterKnotReportDetailByPageAsync(role, month, type, 1, page_size, cancellationToken);
        if (data.List.Count < page_size)
        {
            return data;
        }
        for (int i = 2; ; i++)
        {
            var addData = await GetInterKnotReportDetailByPageAsync(role, month, type, i, page_size, cancellationToken);
            data.List.AddRange(addData.List);
            if (addData.List.Count < page_size)
            {
                break;
            }
        }
        return data;
    }



    /// <summary>
    /// 国际服养成指南 badge 登录，换取 <c>e_nap_token</c>。
    /// 主机 <c>sg-act-public-api</c>；浏览器 UA；禁止 x-rpc-device_id。
    /// </summary>
    public override async Task<string> LoginZZZCultivateBadgeAsync(GameRecordRole role, string language, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        string lang = LanguageUtil.FilterLanguage(language);
        Language = lang;
        var body = new ZZZCultivateBadgeLoginBody
        {
            GameBiz = "nap_global",
            Lang = lang,
            Region = role.Region,
            Uid = role.Uid.ToString(),
        };
        const string url = "https://sg-act-public-api.hoyolab.com/common/badge/v1/login/account";
        string json = JsonSerializer.Serialize(body, typeof(ZZZCultivateBadgeLoginBody), GameRecordJsonContext.Default);
        string cookie = ApplyMi18nLangToCookie(role.Cookie, lang);
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, Application_Json),
        };
        request.Headers.Add(Cookie, cookie);
        request.Headers.Add(Referer, "https://act.hoyolab.com/zzz/gt/character-builder-h/index.html");
        request.Headers.Add("Origin", "https://act.hoyolab.com");
        request.Headers.Add(x_rpc_app_version, "1.5.0");
        request.Headers.Add(x_rpc_client_type, "5");
        request.Headers.Add(x_rpc_language, lang);
        request.Headers.Add("x-rpc-lang", lang);
        if (!string.IsNullOrWhiteSpace(DeviceFp))
        {
            request.Headers.Add(x_rpc_device_fp, DeviceFp);
        }
        var (wrapper, response) = await SendCultivateBadgeLoginAsync(request, cancellationToken);
        if (wrapper is null)
        {
            throw new miHoYoApiException(-1, "Can not parse the response body.");
        }
        if (wrapper.Retcode != 0)
        {
            throw new miHoYoApiException(wrapper.Retcode, wrapper.Message);
        }
        return MergeCookieFromSetCookie(cookie, response);
    }


    /// <summary>
    /// 养成指南 item_list（国际服 sg-act-public-api）。须已合并 e_nap_token；禁止 x-rpc-device_id。
    /// </summary>
    public override async Task<UpgradeGuideItemList> GetZZZUpgradeGuideItemListAsync(GameRecordRole role, string cookie, int avatar_id = 1011, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-act-public-api.hoyolab.com/event/nap_cultivate_tool/user/item_list?uid={role.Uid}&region={role.Region}&avatar_id={avatar_id}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, ApplyMi18nLangToCookie(cookie, Language));
        request.Headers.Add(Referer, "https://act.hoyolab.com/zzz/gt/character-builder-h/index.html");
        request.Headers.Add("Origin", "https://act.hoyolab.com");
        request.Headers.Add(x_rpc_app_version, "1.5.0");
        request.Headers.Add(x_rpc_client_type, "5");
        request.Headers.Add(x_rpc_language, Language);
        request.Headers.Add("x-rpc-lang", Language);
        if (!string.IsNullOrWhiteSpace(DeviceFp))
        {
            request.Headers.Add(x_rpc_device_fp, DeviceFp);
        }
        return await CommonSendCultivateAsync<UpgradeGuideItemList>(request, cancellationToken);
    }



    /// <summary>
    /// 养成指南请求（国际服 sg-act-public-api）。禁止 x-rpc-device_id；名称语言由 mi18nLang 与 x-rpc-lang 决定。
    /// </summary>
    protected override HttpRequestMessage CreateZZZCultivateRequest(GameRecordRole role, string cookie, HttpMethod method, string pathAndQuery, object? body)
    {
        var request = new HttpRequestMessage(method, BuildZZZCultivateUrl("sg-act-public-api.hoyolab.com", role, pathAndQuery))
        {
            Content = CreateZZZCultivateContent(body),
        };
        request.Headers.Add(Cookie, ApplyMi18nLangToCookie(cookie, Language));
        request.Headers.Add(Referer, "https://act.hoyolab.com/zzz/gt/character-builder-h/index.html");
        request.Headers.Add(x_rpc_app_version, "1.5.0");
        request.Headers.Add(x_rpc_client_type, "5");
        request.Headers.Add(x_rpc_language, Language);
        request.Headers.Add("x-rpc-lang", Language);
        request.Headers.Add("x-rpc-cultivate_source", "pc");
        // 网页每个请求都带；不带时代理人列表不含未实装的预告代理人
        request.Headers.Add("x-rpc-is_teaser", "1");
        if (!string.IsNullOrWhiteSpace(DeviceFp))
        {
            request.Headers.Add(x_rpc_device_fp, DeviceFp);
        }
        return request;
    }



    /// <summary>
    /// 养成指南 icon_info（国际服）。
    /// </summary>
    public override async Task<UpgradeGuidIconInfo> GetZZZUpgradeGuideIconInfoAsync(GameRecordRole role, string cookie, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-act-public-api.hoyolab.com/event/nap_cultivate_tool/user/icon_info?uid={role.Uid}&region={role.Region}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, ApplyMi18nLangToCookie(cookie, Language));
        request.Headers.Add(Referer, "https://act.hoyolab.com/zzz/gt/character-builder-h/index.html");
        request.Headers.Add("Origin", "https://act.hoyolab.com");
        request.Headers.Add(x_rpc_app_version, "1.5.0");
        request.Headers.Add(x_rpc_client_type, "5");
        request.Headers.Add(x_rpc_language, Language);
        request.Headers.Add("x-rpc-lang", Language);
        if (!string.IsNullOrWhiteSpace(DeviceFp))
        {
            request.Headers.Add(x_rpc_device_fp, DeviceFp);
        }
        return await CommonSendCultivateAsync<UpgradeGuidIconInfo>(request, cancellationToken);
    }



    /// <summary>
    /// 官方抽卡统计总览（国际服 sg-act-public-api）。
    /// </summary>
    public override Task<ZZZGachaStatIndex> GetZZZGachaStatIndexAsync(GameRecordRole role, string cookie, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-act-public-api.hoyolab.com/event/nap_gacha_record/api/zzz/index?uid={role.Uid}&region={role.Region}";
        return SendZZZGachaStatRequestAsync<ZZZGachaStatIndex>(url, cookie, cancellationToken);
    }


    /// <summary>
    /// 官方抽卡统计当前版本卡池（国际服 sg-act-public-api）。
    /// </summary>
    public override Task<ZZZGachaPoolStatData> GetZZZGachaCurrentPoolStatAsync(GameRecordRole role, string cookie, int gachaType, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-act-public-api.hoyolab.com/event/nap_gacha_record/api/zzz/cur_pool_stat?uid={role.Uid}&region={role.Region}&gacha_type={gachaType}";
        return SendZZZGachaStatRequestAsync<ZZZGachaPoolStatData>(url, cookie, cancellationToken);
    }


    /// <summary>
    /// 官方抽卡统计历史版本（国际服 sg-act-public-api）。
    /// </summary>
    public override Task<ZZZGachaPoolStatData> GetZZZGachaHistoryPoolStatAsync(GameRecordRole role, string cookie, int gachaType, IReadOnlyList<string> versions, CancellationToken cancellationToken = default)
    {
        var url = $"https://sg-act-public-api.hoyolab.com/event/nap_gacha_record/api/zzz/hist_pool_stat?uid={role.Uid}&region={role.Region}&gacha_type={gachaType}&vers={string.Join(',', versions)}";
        return SendZZZGachaStatRequestAsync<ZZZGachaPoolStatData>(url, cookie, cancellationToken);
    }


    /// <summary>
    /// 发送官方抽卡统计请求：只靠 Cookie（国际服 Cookie 自带 DEVICEFP），不带 DS 与 x-rpc 头。
    /// </summary>
    /// <typeparam name="T">响应数据类型。</typeparam>
    /// <param name="url">完整请求地址。</param>
    /// <param name="cookie">badge 登录后合并的 Cookie。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>响应 data。</returns>
    private Task<T> SendZZZGachaStatRequestAsync<T>(string url, string cookie, CancellationToken cancellationToken) where T : class
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(Cookie, ApplyMi18nLangToCookie(cookie, Language));
        request.Headers.Add(Referer, "https://act.hoyolab.com/");
        return CommonSendCultivateAsync<T>(request, cancellationToken);
    }


    /// <summary>
    /// 将 Cookie 中的 <c>mi18nLang</c> 设为指定语言；不存在则追加，便于多语言循环请求。
    /// </summary>
    private static string ApplyMi18nLangToCookie(string? cookie, string lang)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            return $"mi18nLang={lang}";
        }
        if (cookie.Contains("mi18nLang=", StringComparison.OrdinalIgnoreCase))
        {
            return System.Text.RegularExpressions.Regex.Replace(cookie, @"mi18nLang=[^;]*", $"mi18nLang={lang}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        return cookie.TrimEnd(' ', ';') + $"; mi18nLang={lang}";
    }



    /// <summary>
    /// 绝区零实时便笺
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<ZZZDailyNote> GetZZZDailyNoteAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/note?server={role.Region}&role_id={role.Uid}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<ZZZDailyNote>(request, cancellationToken);
    }


    /// <summary>
    /// 绝区零临界推演
    /// </summary>
    /// <param name="role"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<ThresholdSimulationAbstractInfo> GetZZZThresholdSimulationAbstractInfoAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/void_front_battle_abstract_info?region={role.Region}&uid={role.Uid}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<ThresholdSimulationAbstractInfo>(request, cancellationToken);
    }



    /// <summary>
    /// 绝区零临界推演
    /// </summary>
    /// <param name="role"></param>
    /// <param name="void_front_id"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public override async Task<ThresholdSimulationDetailInfo> GetZZZThresholdSimulationDetailInfoAsync(GameRecordRole role, int void_front_id, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/void_front_battle_detail?region={role.Region}&uid={role.Uid}&void_front_id={void_front_id}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<ThresholdSimulationDetailInfo>(request, cancellationToken);
    }



    /// <summary>
    /// 绝区零活动日历。地址按国服路径套 HoYoLAB 主机，未抓包核对。
    /// </summary>
    /// <param name="role">绝区零角色。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>活动列表。</returns>
    public override async Task<ZZZActivityCalendar> GetZZZActivityCalendarAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/activity_calendar?uid={role.Uid}&region={role.Region}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<ZZZActivityCalendar>(request, cancellationToken);
    }



    /// <summary>
    /// 绝区零调频日历。地址按国服路径套 HoYoLAB 主机，未抓包核对。
    /// </summary>
    /// <param name="role">绝区零角色。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>频段列表。</returns>
    public override async Task<ZZZGachaCalendar> GetZZZGachaCalendarAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        string url = $"https://sg-public-api.hoyolab.com/event/game_record_zzz/api/zzz/gacha_calendar?uid={role.Uid}&region={role.Region}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddZZZGameRecordH5Headers(request, role, url);
        return await CommonSendAsync<ZZZGachaCalendar>(request, cancellationToken);
    }



    #endregion




}
