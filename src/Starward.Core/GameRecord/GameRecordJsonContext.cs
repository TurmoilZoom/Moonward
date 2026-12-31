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
using Starward.Core.GameRecord.StarRail.TrailblazeCalendar;
using Starward.Core.GameRecord.ZZZ.ActivityCalendar;
using Starward.Core.GameRecord.ZZZ.DailyNote;
using Starward.Core.GameRecord.ZZZ.DeadlyAssault;
using Starward.Core.GameRecord.ZZZ.GachaRecord;
using Starward.Core.GameRecord.ZZZ.GachaStat;
using Starward.Core.GameRecord.ZZZ.InterKnotReport;
using Starward.Core.GameRecord.ZZZ.ShiyuDefense;
using Starward.Core.GameRecord.SignIn;
using Starward.Core.GameRecord.Passport;
using Starward.Core.GameRecord.ZZZ.ThresholdSimulation;
using Starward.Core.GameRecord.ZZZ.UpgradeGuide;
using Starward.Core.JsonConverter;
using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord;


[JsonSerializable(typeof(miHoYoApiWrapper<GameRecordUserWrapper>))]
[JsonSerializable(typeof(miHoYoApiWrapper<GameRecordRoleWrapper>))]
[JsonSerializable(typeof(miHoYoApiWrapper<GameRecordIndex>))]
[JsonSerializable(typeof(miHoYoApiWrapper<SpiralAbyssInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<StygianOnslaughtWrapper>))]
[JsonSerializable(typeof(miHoYoApiWrapper<TravelersDiarySummary>))]
[JsonSerializable(typeof(miHoYoApiWrapper<TravelersDiaryDetail>))]
[JsonSerializable(typeof(miHoYoApiWrapper<TrailblazeCalendarSummary>))]
[JsonSerializable(typeof(miHoYoApiWrapper<TrailblazeCalendarDetail>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ForgottenHallInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<PureFictionInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ApocalypticShadowInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<SimulatedUniverseInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ChallengePeakData>))]
[JsonSerializable(typeof(miHoYoApiWrapper<DeviceFpResult>))]
[JsonSerializable(typeof(miHoYoApiWrapper<DeviceExtListResult>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ImaginariumTheaterWarpper>))]
[JsonSerializable(typeof(miHoYoApiWrapper<InterKnotReportSummary>))]
[JsonSerializable(typeof(miHoYoApiWrapper<InterKnotReportDetail>))]
[JsonSerializable(typeof(miHoYoApiWrapper<UpgradeGuideItemList>))]
[JsonSerializable(typeof(miHoYoApiWrapper<UpgradeGuidIconInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<object>))]
[JsonSerializable(typeof(ZZZCultivateBadgeLoginBody))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZCultivateAvatarBasicList>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZCultivateAvatarDetailList>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZCultivateCalcResult>))]
[JsonSerializable(typeof(ZZZCultivateAvatarDetailRequest))]
[JsonSerializable(typeof(ZZZCultivateCalcRequest))]
[JsonSerializable(typeof(miHoYoApiWrapper<GenshinDailyNote>))]
[JsonSerializable(typeof(miHoYoApiWrapper<StarRailDailyNote>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ShiyuDefenseWrapper>))]
[JsonSerializable(typeof(miHoYoApiWrapper<DeadlyAssaultInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZDailyNote>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZGachaRecordData>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZGachaStatIndex>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZGachaPoolStatData>))]
[JsonSerializable(typeof(miHoYoApiWrapper<GameAuthKey>))]
[JsonSerializable(typeof(GenAuthKeyPostBody))]
[JsonSerializable(typeof(GameAuthKey))]
[JsonSerializable(typeof(miHoYoApiWrapper<BH3DailyNote>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ThresholdSimulationAbstractInfo>))]
// 活动日历（原神 act_calendar 为 POST）
[JsonSerializable(typeof(ZZZCalendarReward))]
[JsonSerializable(typeof(miHoYoApiWrapper<GenshinActivityCalendar>))]
[JsonSerializable(typeof(GenshinActivityCalendarRequest))]
[JsonSerializable(typeof(miHoYoApiWrapper<StarRailActivityCalendar>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZActivityCalendar>))]
[JsonSerializable(typeof(miHoYoApiWrapper<ZZZGachaCalendar>))]
// 每日签到（luna/sol）请求与响应类型
[JsonSerializable(typeof(miHoYoApiWrapper<SignInRewardInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<SignInReward>))]
[JsonSerializable(typeof(miHoYoApiWrapper<SignInResignInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<SignInResult>))]
[JsonSerializable(typeof(SignInPostBody))]
// 星布谷地战绩（game_record_hyg）
[JsonSerializable(typeof(miHoYoApiWrapper<HygRoleBasicInfo>))]
// 短信验证码登录（passport）
[JsonSerializable(typeof(miHoYoApiWrapper<CreateLoginCaptchaResult>))]
[JsonSerializable(typeof(miHoYoApiWrapper<LoginByMobileCaptchaResult>))]
[JsonSerializable(typeof(miHoYoApiWrapper<CookieTokenBySTokenResult>))]
[JsonSerializable(typeof(miHoYoApiWrapper<PassportExchangeResult>))]
[JsonSerializable(typeof(CaptchaAigis))]
[JsonSerializable(typeof(CreateLoginCaptchaResult))]
[JsonSerializable(typeof(LoginByMobileCaptchaResult))]
[JsonSerializable(typeof(PassportToken))]
[JsonSerializable(typeof(PassportUserInfo))]
[JsonSerializable(typeof(CookieTokenBySTokenResult))]
[JsonSerializable(typeof(PassportExchangeRequest))]
[JsonSerializable(typeof(PassportExchangeResult))]
// 国际服密码登录（HoYoverse passport）
[JsonSerializable(typeof(miHoYoApiWrapper<HoyoverseLoginResult>))]
[JsonSerializable(typeof(miHoYoApiWrapper<HoyoverseSmartCaptchaResult>))]
[JsonSerializable(typeof(miHoYoApiWrapper<HoyoverseGetBySTokenResult>))]
[JsonSerializable(typeof(miHoYoApiWrapper<System.Text.Json.Nodes.JsonNode>))]
[JsonSerializable(typeof(HoyoverseLoginByPasswordRequest))]
[JsonSerializable(typeof(HoyoverseLoginResult))]
[JsonSerializable(typeof(HoyoverseRiskVerify))]
[JsonSerializable(typeof(HoyoverseRiskVerifyDetail))]
[JsonSerializable(typeof(HoyoverseSmartCaptchaRequest))]
[JsonSerializable(typeof(HoyoverseSmartCaptchaResult))]
[JsonSerializable(typeof(HoyoverseGetBySTokenRequest))]
[JsonSerializable(typeof(HoyoverseGetBySTokenResult))]
[JsonSerializable(typeof(DateTimeObjectJsonConverter.DateTimeObject))]
internal partial class GameRecordJsonContext : JsonSerializerContext
{

}
