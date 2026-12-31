using Starward.Features.Database;
using System;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 备份内容规则（<see cref="BackupDataPolicy"/>）与备份文件命名（<see cref="DatabaseBackupNaming"/>）：
/// 凭证与本机状态不进备份，其余设置（含路径类）照常备份。
/// </summary>
public class BackupDataPolicyTests
{

    [Theory]
    [InlineData("GameRecordUser", nameof(BackupTableKind.Local))]
    [InlineData("GameRecordRole", nameof(BackupTableKind.Local))]
    [InlineData("GachaLogUrl", nameof(BackupTableKind.Local))]
    [InlineData("KVT", nameof(BackupTableKind.Local))]
    [InlineData("Setting", nameof(BackupTableKind.Setting))]
    [InlineData("sqlite_sequence", nameof(BackupTableKind.Ignored))]
    [InlineData("PlayTimeItem_dg_tmp", nameof(BackupTableKind.Ignored))]
    [InlineData(BackupDataPolicy.InfoTable, nameof(BackupTableKind.Ignored))]
    [InlineData("GenshinGachaItem", nameof(BackupTableKind.Data))]
    [InlineData("PlayTimeItem", nameof(BackupTableKind.Data))]
    [InlineData("PlayTimeHardware", nameof(BackupTableKind.Data))]
    [InlineData("GachaItemName", nameof(BackupTableKind.Data))]
    public void Table_IsClassified(string table, string expected)
    {
        // 枚举是 internal，公开的测试方法不能直接用它做参数
        Assert.Equal(Enum.Parse<BackupTableKind>(expected), BackupDataPolicy.ClassifyTable(table));
    }


    [Theory]
    // 设备指纹与云游戏凭证
    [InlineData("HyperionDeviceId")]
    [InlineData("HyperionDeviceFp")]
    [InlineData("HyperionDeviceFpLastUpdateTime")]
    [InlineData("HyperionDeviceFpPayloadVersion")]
    [InlineData("HyperionDeviceAndroidId")]
    [InlineData("cloud_game_combo_token_nap_cn_123456")]
    // 本机状态与缓存
    [InlineData("LastAppVersion")]
    [InlineData("LastUpdateCheckTime")]
    [InlineData("GenshinBeyondGachaInfoETag")]
    [InlineData("ZZZGachaMetadataAutoPublishLastRunTicks")]
    [InlineData("auto_sign_in_last_failure_ticks_hk4e_cn_100000001")]
    [InlineData("calendar_sent_hk4e_cn_100000001")]
    [InlineData("cloud_game_free_time_claimed_date_nap_cn_123456")]
    [InlineData("bg_hk4e_cn")]
    [InlineData("version_poster_hk4e_cn")]
    [InlineData("game_background_ids_hk4e_cn")]
    [InlineData("BackupFolder")]
    [InlineData("CloudBackupServer")]
    [InlineData("CloudBackupUserName")]
    [InlineData("CloudBackupLastUploadTime")]
    public void LocalSetting_IsNotBackedUp(string key)
    {
        Assert.False(BackupDataPolicy.IsSettingBackedUp(key));
    }


    [Theory]
    [InlineData("EnablePreviewRelease")]
    [InlineData("calendar_notify_hk4e_cn_100000001")]
    [InlineData("calendar_notify_event_hk4e_cn_100000001")]
    [InlineData("calendar_notify_challenge_nap_global_600000001")]
    [InlineData("CurrentGameBiz")]
    [InlineData("use_version_poster_hk4e_cn")]
    [InlineData("start_argument_hk4e_cn")]
    [InlineData("cloud_game_selected_account_nap_cn")]
    [InlineData("ZZZGachaMetadataAutoPublishEnabled")]
    [InlineData("IgnoreVersion")]
    // 覆盖还原时要从备份里读出自定义游戏，接回它们的游戏时长
    [InlineData("CustomGames")]
    [InlineData("RemovedCustomGames")]
    // 路径类：还原不改设置，备份进去也不会覆盖本机
    [InlineData("DefaultGameInstallationPath")]
    [InlineData("last_install_path_hk4e_cn")]
    [InlineData("install_path_hk4e_cn")]
    // 本机前缀 bg_ 不能吃掉 custom_bg_
    [InlineData("custom_bg_hkrpg_cn")]
    public void NormalSetting_IsBackedUp(string key)
    {
        Assert.True(BackupDataPolicy.IsSettingBackedUp(key));
    }


    [Fact]
    public void FileName_RoundTrips()
    {
        var time = new DateTime(2026, 10, 24, 15, 30, 5);
        foreach (BackupKind kind in new[] { BackupKind.Manual, BackupKind.BeforeUpgrade, BackupKind.BeforeRestore, BackupKind.BeforeLanSync })
        {
            string name = DatabaseBackupNaming.GetFileName(time, kind);
            Assert.True(DatabaseBackupNaming.TryParse(name, out DateTime parsedTime, out BackupKind parsedKind, out bool legacy));
            Assert.Equal(time, parsedTime);
            Assert.Equal(kind, parsedKind);
            Assert.False(legacy);
        }
        Assert.Equal("MoonwardBackup_20261024_153005.7z", DatabaseBackupNaming.GetFileName(time, BackupKind.Manual));
    }


    [Theory]
    [InlineData("StarwardDatabase_20260901_120000.7z", nameof(BackupKind.Manual))]
    [InlineData("StarwardDatabase_AutoBackup_20260901_120000.7z", nameof(BackupKind.LegacyAuto))]
    [InlineData("StarwardDatabase_BeforeLanSync_20260901_120000.db", nameof(BackupKind.BeforeLanSync))]
    public void LegacyFileName_IsRecognized(string name, string kind)
    {
        Assert.True(DatabaseBackupNaming.TryParse(name, out DateTime time, out BackupKind parsedKind, out bool legacy));
        Assert.Equal(new DateTime(2026, 9, 1, 12, 0, 0), time);
        Assert.Equal(Enum.Parse<BackupKind>(kind), parsedKind);
        Assert.True(legacy);
    }


    [Theory]
    [InlineData("MoonwardBackup_20261024_153005_Manual.7z")]
    [InlineData("MoonwardBackup_20261024_153005_LegacyAuto.7z")]
    [InlineData("MoonwardBackup_20261024_153005_Unknown.7z")]
    [InlineData("MoonwardBackup_20261024_153005.db")]
    [InlineData("StarwardDatabase_20260901_120000.db")]
    [InlineData("StarwardDatabase_BeforeLanSync_20260901_120000.7z")]
    [InlineData("MoonwardBackup_20261324_153005.7z")]
    [InlineData("notes.txt")]
    public void UnknownFileName_IsRejected(string name)
    {
        Assert.False(DatabaseBackupNaming.TryParse(name, out _, out _, out _));
    }


    [Fact]
    public void Prune_KeepsNewestOfSameKind_AndNeverLegacy()
    {
        var names = new System.Collections.Generic.List<string>();
        for (int i = 1; i <= 12; i++)
        {
            names.Add(DatabaseBackupNaming.GetFileName(new DateTime(2026, 10, i, 8, 0, 0), BackupKind.Manual));
        }
        for (int i = 1; i <= 5; i++)
        {
            names.Add(DatabaseBackupNaming.GetFileName(new DateTime(2026, 10, i, 9, 0, 0), BackupKind.BeforeRestore));
        }
        names.Add("StarwardDatabase_20200101_000000.7z");
        names.Add("StarwardDatabase_BeforeLanSync_20200101_000000.db");

        var manual = DatabaseBackupNaming.GetFilesToPrune(names, BackupKind.Manual);
        Assert.Equal(new[] { DatabaseBackupNaming.GetFileName(new DateTime(2026, 10, 2, 8, 0, 0), BackupKind.Manual), DatabaseBackupNaming.GetFileName(new DateTime(2026, 10, 1, 8, 0, 0), BackupKind.Manual) }, manual);

        var restore = DatabaseBackupNaming.GetFilesToPrune(names, BackupKind.BeforeRestore);
        Assert.Equal(2, restore.Count);
        Assert.All(restore, name => Assert.Contains("_BeforeRestore", name));

        Assert.Empty(DatabaseBackupNaming.GetFilesToPrune(names, BackupKind.BeforeLanSync));
    }

}
