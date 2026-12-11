using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UIElements;

// FM 27.2 build 27154886：常规 PA 评估与比赛情报故事对照。
[BepInPlugin("local.fm27.dynamic-pa", "FM27 Dynamic PA", "0.5.33")]
public sealed class DynamicPaPlugin : BasePlugin
{
    internal static BepInEx.Logging.ManualLogSource Sink;
    internal static DynamicPaPlugin Instance;

    // 供 LifeBridge 反射调用（生活页 → 设置 → 调试 的引擎开关区）
    public static void BuildLifeSettings(VisualElement host) { DynamicPaEngine.BuildLifeSettings(host); }

    public override void Load()
    {
        Instance = this;
        Sink = Log;
        DynamicPaConfig.Bind(Config);
        try { new Harmony("local.fm27.dynamic-pa.career-ui").PatchAll(typeof(ScoutCareerLifecycle)); }
        catch (Exception ex) { Log.LogWarning("动态 PA 存档界面挂载失败，已关闭 F3 和悬浮球：" + ex.Message); }
        try { new Harmony("local.fm27.dynamic-pa.managed-club").PatchAll(typeof(PaManagedClubLifecycle)); }
        catch (Exception ex) { Log.LogWarning("动态 PA 任职俱乐部绑定失败：" + ex.Message); }
        AddComponent<DynamicPaDriver>();
        Log.LogInfo("Dynamic PA 0.5.33 candidate loaded. FM 27.2 build 27154886；四种高速旋转、球面拖影与原版呼吸光圈。");
    }
}

[HarmonyPatch]
internal static class PaManagedClubLifecycle
{
    [HarmonyPostfix, HarmonyPatch(typeof(GameWorldTabsAndBookmarksModule), "Init")]
    static void Init() => DynamicPaEngine.ObserveManagedClubSource();

    [HarmonyPostfix, HarmonyPatch(typeof(GameWorldTabsAndBookmarksModule), "OnGameCurrentManagerChanged")]
    static void ManagerChanged() => DynamicPaEngine.ObserveManagedClubSource();

    [HarmonyPostfix, HarmonyPatch(typeof(GameWorldTabsAndBookmarksModule), "OnHumanJobState")]
    static void JobChanged() => DynamicPaEngine.ObserveManagedClubSource();

    [HarmonyPostfix, HarmonyPatch(typeof(GameWorldTabsAndBookmarksModule), "OnHumanTeamUniqueIDChanged")]
    static void TeamChanged() => DynamicPaEngine.ObserveManagedClubSource();

    [HarmonyPostfix, HarmonyPatch(typeof(GameWorldTabsAndBookmarksModule), "OnHumanTeamSet")]
    static void ActiveTeamBound() => DynamicPaEngine.ObserveManagedClubSource();
}

[HarmonyPatch]
internal static class ScoutCareerLifecycle
{
    [HarmonyPostfix, HarmonyPatch(typeof(FM.UI.GameWorldPanel), "Start")]
    static void EnterGameWorld(FM.UI.GameWorldPanel __instance)
    {
        DynamicPaEngine.EnterScoutCareer(__instance.Pointer);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(FM.UI.GameWorldPanel), "OnDestroy")]
    static void LeaveGameWorld(FM.UI.GameWorldPanel __instance)
    {
        DynamicPaEngine.LeaveScoutCareer(__instance.Pointer);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(FM.UI.NewGameHandlerModule), "StartNewGameSetup")]
    static void BeginCreation() { DynamicPaEngine.BeginCreation(); }

    [HarmonyPrefix, HarmonyPatch(typeof(FM.UI.LoadGameHandlerModule), "StartLoadingSave")]
    static void CaptureLoadSelection(SI.Core.Record __0)
    {
        try { DynamicPaEngine.CaptureLoadSelection(__0); }
        catch (Exception e) { DynamicPaPlugin.Sink.LogWarning("动态 PA 无法读取文件选择：" + e.Message); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(FM.GamePlugin.GameInteropSubsystem), "SendEvent")]
    static void Outgoing(uint __0, SI.Core.TypedValue __2)
    {
        try { DynamicPaEngine.ObserveCareerRequest(__0, __2); }
        catch (Exception e) { DynamicPaPlugin.Sink.LogWarning("动态 PA 存档请求读取失败：" + e.Message); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(SI.Core.EventSubsystem), "SendEvent")]
    static void Incoming(SI.Core.EventBase __0)
    {
        try
        {
            if (__0 == null || !DynamicPaEngine.WatchesCareerSignals()) return;
            var signal = __0.TryCast<SI.Interop.EventFromPlugin>();
            if (signal != null) DynamicPaEngine.ObserveCareerResult(signal.ID, signal.Value);
        }
        catch (Exception e) { DynamicPaPlugin.Sink.LogWarning("动态 PA 存档回执读取失败：" + e.Message); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(FM.UI.IntroPanel), "Start")]
    static void EnterIntro() { OpenFrontEnd(); }

    [HarmonyPrefix, HarmonyPatch(typeof(FM.UI.IntroPanel), "ShowBasePanels")]
    static void OpenFrontEnd()
    {
        DynamicPaEngine.ObserveIntro();
    }
}

internal static class DynamicPaConfig
{
    internal static ConfigFile File;

    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<bool> ShowOverlay;
    internal static ConfigEntry<bool> EnableWrites;
    internal static ConfigEntry<bool> OnlyManagedClub;

    // 月度窗口（惊喜度样本门槛）
    internal static ConfigEntry<int> MinMinutes;
    internal static ConfigEntry<int> MinRated;
    internal static ConfigEntry<int> MinPeerCount;
    internal static ConfigEntry<int> EMinSamples;

    // 余额写入
    internal static ConfigEntry<int> CooldownDays;
    internal static ConfigEntry<int> MaxGainPerSeason;
    internal static ConfigEntry<int> MaxLossPerSeason;
    internal static ConfigEntry<int> CareerMaxGain;
    internal static ConfigEntry<int> MaxWritesPerRun;

    // v2.4 证据分层（置信度/收缩/确认门槛）
    internal static ConfigEntry<int> SampleK;
    internal static ConfigEntry<int> ConfirmRated2;
    internal static ConfigEntry<int> ConfirmRated3;
    internal static ConfigEntry<int> ConfirmMinutes2;
    internal static ConfigEntry<int> ConfirmMinutes3;
    internal static ConfigEntry<double> DownBalanceGate;
    internal static ConfigEntry<int> DownRated2;
    internal static ConfigEntry<int> DownMinutes2;
    internal static ConfigEntry<int> ScoutReadLimit;
    internal static ConfigEntry<string> GraphicsRoot;

    // 水货重估（PA 下降，默认开）
    internal static ConfigEntry<bool> AllowDecrease;

    // 双向锁
    internal static ConfigEntry<int> LockYoungDays;
    internal static ConfigEntry<int> LockAdultDays;
    internal static ConfigEntry<int> LockYoungAgeMax;

    // 曲线
    internal static ConfigEntry<bool> UsePositionCurve;
    internal static ConfigEntry<bool> UseStyleCurve;

    internal static ConfigEntry<bool> ObserveStories;

    // 邮件暂存与探针
    internal static ConfigEntry<bool> MailOutbox;
    internal static ConfigEntry<string> OutboxDir;
    internal static ConfigEntry<string> SnapshotDirectory;
    internal static ConfigEntry<bool> ProbeEnabled;
    internal static ConfigEntry<string> ProbeDir;

    // UI 注入（锚点由探针校准后填入；为空时对应引擎待机不动作）
    internal static ConfigEntry<bool> UiArrows;
    internal static ConfigEntry<string> UiAnchors;
    internal static ConfigEntry<int> SelectedPlayerOffset;
    internal static ConfigEntry<bool> ProbeUiTree;
    internal static ConfigEntry<bool> ProbeSelectedUid;
    internal static ConfigEntry<bool> PortalReport;
    internal static ConfigEntry<string> PortalAnchors;
    internal static ConfigEntry<float> UiPollSeconds;
    internal static ConfigEntry<bool> ScoutTab;
    internal static ConfigEntry<bool> FloatBall;
    internal static ConfigEntry<bool> FloatingPaMotion;
    internal static ConfigEntry<bool> ShowExactReportPa;
    internal static ConfigEntry<bool> CloseForSession;

    // 旧键（v0.3 遗留，保留以防配置损坏；v2.3 引擎不使用）
    internal static ConfigEntry<double> PeerMargin;
    internal static ConfigEntry<double> BigFiveBonus;
    internal static ConfigEntry<int> LeagueTier;
    internal static ConfigEntry<bool> UseAgeGate;
    internal static ConfigEntry<double> BadMargin;
    internal static ConfigEntry<int> MinMinutesForDecrease;
    internal static ConfigEntry<int> MinRatedForDecrease;
    internal static ConfigEntry<int> MinAgeForDecrease;

    internal static string DefaultOutboxRoot()
    {
        try
        {
            string plugins = Paths.PluginPath;
            if (!string.IsNullOrEmpty(plugins))
                return Path.Combine(plugins, "FM27DynamicPA", "mail-outbox");
        }
        catch { }
        return Path.Combine(Paths.ConfigPath, "FM27DynamicPA", "mail-outbox");
    }

    internal static void Bind(ConfigFile cfg)
    {
        File = cfg;
        Enabled = cfg.Bind("General", "Enabled", true, "总开关。关闭后插件不读取、不写入任何球员数据。");
        ShowOverlay = cfg.Bind("General", "ShowOverlay", false, "是否启动桌面悬浮按钮条。默认 false，设置统一在 生活 → 设置 → 调试。");
        EnableWrites = cfg.Bind("General", "EnableWrites", true, "是否真正写回 PA。默认 true；改成 false 只写日志。");
        OnlyManagedClub = cfg.Bind("Scope", "OnlyManagedClub", false, "true=只处理自己执教的俱乐部；false=全库。游戏内按钮可切换。");

        MinMinutes = cfg.Bind("Engine", "MinMinutes", 270, "本月至少出场分钟（惊喜度样本门槛）。");
        MinRated = cfg.Bind("Engine", "MinRated", 4, "本月至少有评分场次。");
        MinPeerCount = cfg.Bind("Engine", "MinPeerCount", 20, "同联赛可比球员少于该数时不评估该联赛。");
        EMinSamples = cfg.Bind("Engine", "EMinSamples", 150, "联赛 CA→评分回归最少样本；不足时回退全联赛池化曲线。");

        CooldownDays = cfg.Bind("Engine", "CooldownDays", 60, "同一球员两次 PA 写入的全局冷却（天）。");
        MaxGainPerSeason = cfg.Bind("Engine", "MaxGainPerSeason", 4, "赛季上涨硬帽（v2.3 刹车三件套）。");
        MaxLossPerSeason = cfg.Bind("Engine", "MaxLossPerSeason", 2, "赛季下调硬帽。");
        CareerMaxGain = cfg.Bind("Engine", "CareerMaxGain", 15, "生涯累计上涨硬帽。");
        MaxWritesPerRun = cfg.Bind("Engine", "MaxWritesPerRun", 300, "单次评估写入上限（含叙事一次性写入）。");

        SampleK = cfg.Bind("Engine", "SampleK", 4, "样本收缩系数 k：shrink=场次/(场次+k)；越大越保守。");
        ConfirmRated2 = cfg.Bind("Engine", "ConfirmRated2", 5, "常规 +2 所需本月评分场次。");
        ConfirmRated3 = cfg.Bind("Engine", "ConfirmRated3", 8, "常规 +3 所需本月评分场次。");
        ConfirmMinutes2 = cfg.Bind("Engine", "ConfirmMinutes2", 360, "常规 +2 所需本月分钟。");
        ConfirmMinutes3 = cfg.Bind("Engine", "ConfirmMinutes3", 540, "常规 +3 所需本月分钟。");
        DownBalanceGate = cfg.Bind("Engine", "DownBalanceGate", 1.5, "常规下调所需负余额绝对值（默认 1.5，给 -2 档留空间）。");
        DownRated2 = cfg.Bind("Engine", "DownRated2", 8, "常规 -2 所需本月评分场次。");
        DownMinutes2 = cfg.Bind("Engine", "DownMinutes2", 540, "常规 -2 所需本月分钟。");
        ScoutReadLimit = cfg.Bind("UI", "ScoutReadLimit", 300, "F3 收件箱最多读取的邮件条数。");
        GraphicsRoot = cfg.Bind("UI", "GraphicsRoot", "", "球员头像根目录。留空自动读取 我的文档\\Sports Interactive\\Football Manager 27\\graphics；OneDrive/自定义目录时填绝对路径。");

        AllowDecrease = cfg.Bind("Engine", "AllowDecrease", true, "水货重估（PA 下降）总开关，v2.3 默认开启。");

        LockYoungDays = cfg.Bind("Engine", "LockYoungDays", 120, "下调后双向锁天数（18-21 岁）。");
        LockAdultDays = cfg.Bind("Engine", "LockAdultDays", 180, "下调后双向锁天数（22 岁以上）。");
        LockYoungAgeMax = cfg.Bind("Engine", "LockYoungAgeMax", 21, "享受短锁的年龄上限。");

        UsePositionCurve = cfg.Bind("Curve", "UsePositionCurve", true, "位置化可修正度（门将 +3 岁等）。");
        UseStyleCurve = cfg.Bind("Curve", "UseStyleCurve", true, "踢法画像修正（组织核心 +1 岁、速度爆点 -1 岁等）。");

        ObserveStories = cfg.Bind("StoryEvidence", "ObserveStories", true, "按本存档核对逐场比赛证据；只记录评估对照。");

        string dataRoot = Path.Combine(Paths.ConfigPath, "FM27DynamicPA");
        string defaultOutbox = DefaultOutboxRoot();
        MailOutbox = cfg.Bind("Output", "MailOutbox", true, "叙事邮件暂存到 outbox 目录（二期接入游戏收件箱）。");
        OutboxDir = cfg.Bind("Output", "OutboxDir", defaultOutbox, "邮件暂存目录。默认在插件目录内（FM27DynamicPA/mail-outbox）。");
        SnapshotDirectory = cfg.Bind("Output", "SnapshotDirectory", "", "留空使用原来的基点目录。只读副本试验可指定独立目录。");
        // 旧版默认值落在 C:\FM27MOD\mail-outbox。升级时只迁移这个旧默认值，
        // 用户自己填的其它绝对路径保持不动。
        try
        {
            string currentOutbox = (OutboxDir.Value ?? "").Trim();
            string oldDefault = @"C:\FM27MOD\mail-outbox";
            if (currentOutbox.Length == 0
                || string.Equals(currentOutbox.TrimEnd('\\'), oldDefault, StringComparison.OrdinalIgnoreCase))
            {
                OutboxDir.Value = defaultOutbox;
                cfg.Save();
            }
        }
        catch { }
        ProbeEnabled = cfg.Bind("Output", "ProbeEnabled", true, "数据探针（层级/伤病/位置样例日志），供二期校准。");
        ProbeDir = cfg.Bind("Output", "ProbeDir", Path.Combine(dataRoot, "probe"), "探针日志目录。默认在 BepInEx 配置目录下。");

        UiArrows = cfg.Bind("UI", "UiArrows", true, "球员面板 PA/CA 箭头注入引擎（锚点为空时待机，不影响游戏）。");
        UiAnchors = cfg.Bind("UI", "UiAnchors", "", "CA/PA 显示元素的锚点名（包含匹配，逗号分隔）。用 uitree 探针日志校准后填入。");
        SelectedPlayerOffset = cfg.Bind("UI", "SelectedPlayerOffset", 0, "GameUi 结构内当前查看球员 UID 的偏移（selected-uid 探针校准后填入）。0=未校准。");
        ProbeUiTree = cfg.Bind("UI", "ProbeUiTree", false, "可视树转储探针（默认关；只在 F3 打开时转储少量，避免启动卡顿）。");
        ProbeSelectedUid = cfg.Bind("UI", "ProbeSelectedUid", true, "选中球员探针：扫描 GameUi 结构找当前查看球员的 UID 偏移。");
        PortalReport = cfg.Bind("UI", "PortalReport", true, "新闻门户 PA 报告卡注入引擎（锚点为空时待机）。");
        PortalAnchors = cfg.Bind("UI", "PortalAnchors", "", "门户消息容器的锚点名。用 uitree 探针校准后填入。");
        UiPollSeconds = cfg.Bind("UI", "UiPollSeconds", 1f, "UITK 轮询间隔（秒）。");
        ScoutTab = cfg.Bind("UI", "ScoutTab", true, "F3 球探报告小窗口（关闭后 F3 不再响应）。");
        FloatBall = cfg.Bind("UI", "FloatBall", true, "显示原版悬浮球与本队 PA 提示。隐藏后 F3 和收件箱仍可使用。默认开启。");
        FloatingPaMotion = cfg.Bind("UI", "FloatingPaMotion", true, "控制正式本队提示的入场。关闭后只显示静态卡片，外圈仍呼吸，手动动效预览仍可播放。");
        ShowExactReportPa = cfg.Bind("UI", "ShowExactReportPa", false, "球探报告显示精确的潜力前后值。默认只显示变动幅度。");
        CloseForSession = cfg.Bind("UI", "CloseForSession", true, "关闭按钮销毁窗口（本次游戏）；F3 可重新打开。关闭则只隐藏。");

        // 旧键（不再参与计算，保留避免老配置文件报错）
        PeerMargin = cfg.Bind("Legacy", "PeerMargin", 0.35, "v0.3 遗留键，v2.3 引擎不使用。");
        BigFiveBonus = cfg.Bind("Legacy", "BigFiveBonus", 0.05, "v0.3 遗留键，v2.3 引擎不使用。");
        LeagueTier = cfg.Bind("Legacy", "LeagueTier", 0, "v0.3 遗留键，v2.3 引擎不使用（改读 competition+0x1AA 层级）。");
        UseAgeGate = cfg.Bind("Legacy", "UseAgeGate", true, "v0.3 遗留键，v2.3 引擎不使用（改用连续可修正度曲线）。");
        BadMargin = cfg.Bind("Legacy", "BadMargin", -0.35, "v0.3 遗留键，v2.3 引擎不使用。");
        MinMinutesForDecrease = cfg.Bind("Legacy", "MinMinutesForDecrease", 900, "v0.3 遗留键，v2.3 引擎不使用。");
        MinRatedForDecrease = cfg.Bind("Legacy", "MinRatedForDecrease", 12, "v0.3 遗留键，v2.3 引擎不使用。");
        MinAgeForDecrease = cfg.Bind("Legacy", "MinAgeForDecrease", 0, "v0.3 遗留键，v2.3 引擎不使用。");
    }

    internal static void ToggleScope()
    {
        OnlyManagedClub.Value = !OnlyManagedClub.Value;
        File.Save();
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 范围切换为 " + (OnlyManagedClub.Value ? "仅本队" : "全库"));
        DynamicPaEngine.ResetBaseline(keepHistory: true);
    }

    internal static void ToggleWrites()
    {
        EnableWrites.Value = !EnableWrites.Value;
        File.Save();
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 写入切换为 " + (EnableWrites.Value ? "开" : "关"));
    }

    internal static void ToggleDecrease()
    {
        AllowDecrease.Value = !AllowDecrease.Value;
        File.Save();
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 水货重估切换为 " + (AllowDecrease.Value ? "开" : "关"));
    }

    internal static void ToggleMail()
    {
        MailOutbox.Value = !MailOutbox.Value;
        File.Save();
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 叙事邮件暂存切换为 " + (MailOutbox.Value ? "开" : "关"));
    }

    internal static void ToggleStories()
    {
        ObserveStories.Value = !ObserveStories.Value;
        File.Save();
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 比赛情报故事评估切换为 " + (ObserveStories.Value ? "开" : "关"));
    }

    internal static void ToggleProbe()
    {
        ProbeEnabled.Value = !ProbeEnabled.Value;
        File.Save();
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 探针切换为 " + (ProbeEnabled.Value ? "开" : "关"));
    }
}

public sealed class DynamicPaDriver : MonoBehaviour
{
    public DynamicPaDriver(IntPtr ptr) : base(ptr) { }

    public void Update() { DynamicPaEngine.Tick(); }
}

internal static class DynamicPaEngine
{
    // FM 27.2 Steam build 27154886（27.1 build 26797085 的地址已失效）。
    const long PlayerArrayPair = 0x58D86C8;
    const long CurrentDate = 0x5883560;
    const long GameUi = 0x58C8870;
    const uint ExpectedTimestamp = 0x6B132166u;
    const uint ExpectedImageSize = 0x17FCC000u;

    // 玩家对象布局（profiles_layout.toml）
    const int PlayerUid = 0x294;
    const int PlayerTeam = 0x130;
    const int PlayerStatsContainer = 0x108;
    const int PlayerFullName = 0x2C8;
    const int PlayerFirstName = 0x2D8;       // name-table entry ptr（已本地化，中文库里就是中文）
    const int PlayerLastName = 0x2E0;
    const int PlayerCommonName = 0x2E8;      // 常用名 entry ptr，null 表示无；游戏优先显示这个
    const int PlayerCa = 0x264;
    const int PlayerPa = 0x266;
    const int PlayerDob = 0x310;
    const int PlayerDobAlt = 0x310 + 0xF8;   // player-coach 位移

    // 传奇补丁固定 UID 段：生日多为 1970 年前，PA 引擎无法可靠还原年龄；
    // 这些人的 PA 应保持源包设定，不参与浮动。
    const uint LegendUidMin = 2002540000u;
    const uint LegendUidMax = 2002549999u;
    const int PlayerInjuries = 0xF8;          // 伤病记录指针
    const int PlayerPositions = 0x150;        // 15×u8 位置评分
    const int PlayerAttrFirst = 0x15F;        // 属性块起点（crossing）
    const int PlayerAttrLast = 0x194;         // 属性块终点（concentration）
    const int PlayerContract = 0x330;
    const int PersonShift = 0xF8;

    // team / club / competition 布局
    const int TeamClub = 0x30;
    const int TeamKind = 0x28;
    const int TeamCompetition = 0x50;
    const int TeamPrevCompetition = 0x60;
    const int CompetitionUid = 0x0C;
    const int ClubUid = 0x0C;
    const int ClubName = 0xC0;
    const int CompName = 0x40;
    const int CompDivLevel = 0x1AA;           // 联赛层级（steam profile）
    const int GameUiLoads = 0x100;
    const int StatsOverallSlot = 72;
    const int StatsBlockSize = 24;
    const int PlayerBlockSize = 0x370;

    // 伤病记录
    const int InjuryKind = 0x08;
    const int InjuryStarted = 0x20;
    const int InjuryLongest = 0x28;
    const int InjuryShortest = 0x2A;
    static readonly int[] InjuryStrides = { 0x30, 0x2C, 0x38 };

    // 位置索引：GK,SW,DL,DC,DR,DM,ML,MC,MR,AML,AMC,AMR,ST,WBL,WBR
    static readonly string[] PositionNames = { "GK", "SW", "DL", "DC", "DR", "DM", "ML", "MC", "MR", "AML", "AMC", "AMR", "ST", "WBL", "WBR" };
    static readonly double[] PositionShifts = { 3.5, 2.0, 0.5, 2.0, 0.5, 1.0, 0.0, 0.5, 0.0, 0.0, 0.0, 0.0, -1.5, 0.5, 0.5 };

    // 可修正度曲线锚点（effAge → m）
    static readonly double[] CurveAge = { 16, 21.5, 23, 25, 27, 29, 32, 34, 36, 40 };
    static readonly double[] CurveVal = { 1.0, 1.0, 0.95, 0.85, 0.75, 0.62, 0.45, 0.35, 0.25, 0.20 };

    static readonly IntPtr Self = GetCurrentProcess();
    static readonly object Gate = new object();

    static bool _initialised;
    static bool _tickLogged;
    static DateTime _nextHeartbeatUtc;
    static bool _profileOk;
    static uint _managedClubUid;
    static string _managedClubNameKey;
    static string _managedClubName = "";
    static uint _previousManagedClub;
    static float _nextManagedClubRead;
    static int _managedClubReadWarnings;
    static int _managedClubUnresolved;
    static string _lastMonth = null;
    static ulong _lastLoadCount;
    static ulong _lastGameUi;
    static DateTime _lastGameDay;
    static bool _needsBaseline = true;
    static int _busy;
    static float _nextPoll;
    static DateTime _retryAfterUtc = DateTime.MinValue;
    static string _snapshotPath;
    static string _saveId;          // 当前存档 outbox 目录名；新档检测到冲突时追加 ~时间戳
    static string _saveIdBase;      // 俱乐部级稳定指纹，用来判断是不是同一支球队
    static string _saveEpoch;       // 新档隔离后缀；同一俱乐部的新档用它换 outbox 目录
    static bool _saveReady;         // 当前存档基准已建立，F3 才显示邮件；旧邮件由基准日期过滤，不再强制空收件箱
    static ulong _lastArrayBegin;   // 球员数组起点变化 = 读档/换档的最可靠信号（LoadCount 在 27.1 读不到）
    static int _snapshotScope = -1;
    static DateTime _baselineSavedAt = DateTime.MinValue;
    static string _baselineMonth = null;
    static string _baselineGameDate = null; // 基准建立时的游戏内日期；早于它的 outbox 邮件一律不是本档的
    static string _saveFileKey = null;      // 当前存档文件：文件名 + 创建时间，用来区分同俱乐部同 UID 的新档
    static DateTime _nextCommandPoll = DateTime.MinValue;
    static string _commandPath;
    static bool _overlayStarted;
    static bool _probeDone;
    static int _outboxThisSession;
    static int _storiesThisSession;
    static int _writesThisSession;
    static string _lastOutboxLines = "";

    static int _dobOffset = PlayerDob;
    static bool _dobResolved;
    static readonly Dictionary<int, int> _dobVotes = new Dictionary<int, int>();
    static int _dobScanned;
    static readonly System.Text.StringBuilder _dobProbe = new System.Text.StringBuilder();
    static int _dobProbeCount;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GetModuleHandle(string moduleName);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr baseAddress, byte[] buffer, IntPtr size, out IntPtr bytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr baseAddress, byte[] buffer, IntPtr size, out IntPtr bytesWritten);

    static long ModuleBase()
    {
        return GetModuleHandle("game_plugin.dll").ToInt64();
    }

    [HideFromIl2Cpp]
    internal static void ResetBaseline(bool keepHistory = false)
    {
        if (!keepHistory)
        {
            lock (Gate) { _snapshots.Clear(); }
            _saveFileKey = null;
        }
        _snapshotScope = -1;
        _lastMonth = null;
        _needsBaseline = true;
        _saveReady = false;
        _retryAfterUtc = DateTime.MinValue;
        _baselineSavedAt = DateTime.MinValue;
        _baselineMonth = null;
        _baselineGameDate = null;
    }

    [HideFromIl2Cpp]
    internal static void StartOverlay()
    {
        if (_overlayStarted) return;
        _overlayStarted = true;
        if (!DynamicPaConfig.ShowOverlay.Value) return;
        try
        {
            string dir = null;
            try { dir = Path.GetDirectoryName(typeof(DynamicPaEngine).Assembly.Location); } catch { }
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Paths.PluginPath, "FM27DynamicPA");
            string dll = Path.Combine(dir, "FM27PAOverlay.dll");
            if (!File.Exists(dll)) return;
            _commandPath = Path.Combine(Paths.ConfigPath, "FM27DynamicPA.command");
            string cfg = Path.Combine(Paths.ConfigPath, "local.fm27.dynamic-pa.cfg");
            var psi = new ProcessStartInfo("dotnet",
                "\"" + dll + "\" " + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture)
                + " \"" + cfg + "\" \"" + _commandPath + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            Process.Start(psi);
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 已启动桌面悬浮按钮 FM27PAOverlay。");
        }
        catch (Exception ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 启动悬浮按钮失败 " + ex.Message);
        }
    }

    [HideFromIl2Cpp]
    static void ProcessCommand()
    {
        if (DateTime.UtcNow < _nextCommandPoll) return;
        _nextCommandPoll = DateTime.UtcNow.AddSeconds(1);
        if (string.IsNullOrEmpty(_commandPath))
            _commandPath = Path.Combine(Paths.ConfigPath, "FM27DynamicPA.command");
        try
        {
            if (!File.Exists(_commandPath)) return;
            string cmd = (File.ReadAllText(_commandPath, Encoding.UTF8) ?? "").Trim().ToLowerInvariant();
            File.Delete(_commandPath);
            if (cmd == "toggle_scope") DynamicPaConfig.ToggleScope();
            else if (cmd == "toggle_writes") DynamicPaConfig.ToggleWrites();
            else if (cmd == "toggle_decrease") DynamicPaConfig.ToggleDecrease();
            else if (cmd == "toggle_mail") DynamicPaConfig.ToggleMail();
            else if (cmd == "toggle_stories") DynamicPaConfig.ToggleStories();
            else if (cmd == "toggle_probe") DynamicPaConfig.ToggleProbe();
            else if (cmd == "toggle_scout") { if (_scoutPageOpen) _scoutHideQueued = true; else _scoutToggleQueued = true; }
            else if (cmd == "rebuild") { ResetBaseline(keepHistory: true); DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 命令请求重建基准，保留已用配额。"); }
        }
        catch (Exception ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 处理命令失败 " + ex.Message);
        }
    }

    [HideFromIl2Cpp]
    internal static void Tick()
    {
        try
        {
            // 快捷键每帧读取（不能挂在 1 秒一次的 UI 轮询里，否则按键帧会被跳过）
            ScoutNavTick();
            PaToastTick();
            if (!DynamicPaConfig.Enabled.Value) return;
            ProcessCommand();
            if (!_tickLogged)
            {
                _tickLogged = true;
                DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: driver tick 已运行。");
            }
            if (!_initialised) { if (!Initialise()) return; }
            if (!_profileOk || !PrepareConfirmedCareer()) return;
            RefreshManagedClub();
            if (_saveReady) StartOverlay();
            UiPoll();
            AnimateScoutBall();

            if (DateTime.UtcNow >= _nextHeartbeatUtc)
            {
                _nextHeartbeatUtc = DateTime.UtcNow.AddSeconds(20);
                DateTime hb;
                bool hbOk = TryReadDate(out hb);
                long mb = ModuleBase();
                ulong hbBegin = mb != 0 ? ReadU64(mb + PlayerArrayPair) : 0;
                ulong hbEnd = mb != 0 ? ReadU64(mb + PlayerArrayPair + 8) : 0;
                DynamicPaPlugin.Sink.LogInfo(string.Format(
                    "DYNAMIC PA: heartbeat date={0} base=0x{1:X} arr={2:X}-{3:X} scope={4} club={5}({6}) baseline={7} month={8} loads={9} busy={10}",
                    hbOk ? hb.ToString("yyyy-MM-dd") : "INVALID", mb, hbBegin, hbEnd,
                    DynamicPaConfig.OnlyManagedClub.Value ? "club" : "full",
                    _managedClubName, _managedClubUid, _needsBaseline, _lastMonth ?? "-", ReadLoadCount(), _busy));
            }

            if (DynamicPaConfig.OnlyManagedClub.Value && _managedClubUid == 0) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 2f;

            DateTime now;
            if (!TryReadDate(out now)) return;
            // FM 启动界面/尚未进档时日期是 1900-01-01；此时绝不能建立基准，
            // 否则新档会被当成“旧档已过一个月”，凭空产生 +1/+3。
            if (now.Year < 2000)
            {
                _lastGameUi = 0;
                return;
            }
            string month = now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            _lastLoadCount = ReadLoadCount();
            _lastGameUi = ReadU64(ModuleBase() + GameUi);
            _lastArrayBegin = ReadU64(ModuleBase() + PlayerArrayPair);

            if (_lastMonth == null)
            {
                _lastMonth = month;
                _needsBaseline = true;
                DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 初次挂载，月份=" + month + "；自动记录基准，本次不修改 PA。");
            }

            bool monthChanged = !string.Equals(_lastMonth, month, StringComparison.Ordinal);
            bool baseline = _needsBaseline;
            if (!monthChanged && !baseline) return;
            if (DateTime.UtcNow < _retryAfterUtc || ActiveSaveBarrier.State != PaSaveBarrier.Phase.Open) return;
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;

            _lastMonth = month;
            bool writes = DynamicPaConfig.EnableWrites.Value;
            string monthKey = month;
            int epoch = Volatile.Read(ref _careerEpoch);
            Task.Run(delegate
            {
                try
                {
                    if (!Evaluate(monthKey, baseline, writes && !baseline, epoch))
                    {
                        _needsBaseline = true;
                        _retryAfterUtc = DateTime.UtcNow.AddSeconds(30);
                    }
                    else
                    {
                        _needsBaseline = false;
                    }
                }
                catch (Exception ex)
                {
                    DynamicPaPlugin.Sink.LogError("DYNAMIC PA: 评估失败 " + ex);
                    _needsBaseline = true;
                    _retryAfterUtc = DateTime.UtcNow.AddSeconds(60);
                }
                finally { Interlocked.Exchange(ref _busy, 0); }
            });
        }
        catch (Exception ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: Update " + ex.Message);
            _retryAfterUtc = DateTime.UtcNow.AddSeconds(30);
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    [HideFromIl2Cpp]
    static bool Initialise()
    {
        _snapshotPath = Path.Combine(Paths.ConfigPath, "FM27DynamicPA.snapshot.txt");
        long module = ModuleBase();
        if (module == 0) return false;

        int pe = ReadI32(module + 0x3C);
        if (pe <= 0 || pe > 0x1000)
        {
            _initialised = true;
            DynamicPaPlugin.Sink.LogError("DYNAMIC PA: PE 头无效，插件停用。base=0x" + module.ToString("X"));
            return false;
        }
        uint timestamp = ReadU32(module + pe + 8);
        uint imageSize = ReadU32(module + pe + 0x50);
        if (timestamp != ExpectedTimestamp || imageSize != ExpectedImageSize)
        {
            _initialised = true;
            _profileOk = false;
            DynamicPaPlugin.Sink.LogError(string.Format(
                "DYNAMIC PA: 游戏版本不匹配（timestamp=0x{0:X8}, image=0x{1:X8}），只支持 FM 27.2 build 27154886。插件只读停用。",
                timestamp, imageSize));
            return false;
        }
        _initialised = true;
        _profileOk = true;

        DynamicPaPlugin.Sink.LogInfo(string.Format(
            "DYNAMIC PA: ready v2.4. build=27154886, scope={0}, club={1} ({2}), writes={3}, decrease={4}, mail={5}, probe={6}。",
            DynamicPaConfig.OnlyManagedClub.Value ? "仅本队" : "全库",
            _managedClubName, _managedClubUid, DynamicPaConfig.EnableWrites.Value,
            DynamicPaConfig.AllowDecrease.Value, DynamicPaConfig.MailOutbox.Value, DynamicPaConfig.ProbeEnabled.Value));
        return true;
    }

    // ============ 联赛元数据与回归 ============

    class CompInfo
    {
        public string Name = "";
        public int DivLevel;
    }

    class LeagueStat
    {
        public double CaSum;
        public double RatingSum;
        public int N;
        public double Sxx;
        public double Sxy;
    }

    static void AccumRegression(LeagueStat st, double ca, double rating)
    {
        st.CaSum += ca;
        st.RatingSum += rating;
        st.N++;
        st.Sxx += ca * ca;
        st.Sxy += ca * rating;
    }

    // 返回 E(ca)：E = intercept + slope*ca
    static void SolveRegression(LeagueStat st, int minSamples, out double slope, out double intercept, out bool ok)
    {
        if (st != null && st.N >= minSamples)
        {
            double meanCa = st.CaSum / st.N;
            double meanRa = st.RatingSum / st.N;
            double denom = st.Sxx - st.N * meanCa * meanCa;
            if (denom > 1e-6)
            {
                slope = (st.Sxy - st.N * meanCa * meanRa) / denom;
                if (slope < 0) slope = 0.005;
                if (slope > 0.06) slope = 0.06;
                intercept = meanRa - slope * meanCa;
                ok = true;
                return;
            }
        }
        slope = 0.02;
        intercept = 6.7 - 0.02 * 120;
        ok = false;
    }

    // ============ 伤病读取 ============

    class InjuryRead
    {
        public int Count;
        public long Sig;
        public int Longest;
        public string KindName = "";
        public string Started = "";
        public int StrideUsed;
    }

    static InjuryRead ReadInjuries(ulong recordPtr, StringBuilder probeHex, bool collectProbe)
    {
        var res = new InjuryRead();
        ulong begin = ReadU64((long)recordPtr);
        ulong end = ReadU64((long)recordPtr + 8);
        if (begin == 0 || end < begin || end - begin > 0x400) return res;
        long span = (long)(end - begin);
        foreach (int stride in InjuryStrides)
        {
            if (span == 0) { res.Count = 0; res.StrideUsed = stride; return res; }
            if (span % stride != 0) continue;
            int n = (int)(span / stride);
            if (n > 20) continue;
            bool allValid = true;
            var tmp = new InjuryRead();
            for (int i = 0; i < n; i++)
            {
                long e = (long)begin + i * stride;
                uint rawStart = ReadU32(e + InjuryStarted);
                int doy = (int)(rawStart & 0x1FF);
                int year = (int)((rawStart >> 16) & 0xFFFF);
                int longest = ReadU16(e + InjuryLongest);
                int shortest = ReadU16(e + InjuryShortest);
                ulong kindPtr = ReadU64(e + InjuryKind);
                if (year < 2000 || year > 2100 || doy < 1 || doy > 366 || longest > 3650 || shortest > 3650 || shortest > longest)
                {
                    allValid = false;
                    break;
                }
                tmp.Longest = Math.Max(tmp.Longest, longest);
                if (i == 0)
                {
                    tmp.Sig = (long)(kindPtr & 0xFFFFFFFF) ^ ((long)rawStart << 3);
                    tmp.Started = year.ToString(CultureInfo.InvariantCulture) + "-" + doy.ToString(CultureInfo.InvariantCulture);
                    if (kindPtr != 0) tmp.KindName = ReadFMString(ReadU64((long)kindPtr + 0x18)) ?? "";
                }
            }
            if (allValid)
            {
                res.Count = n;
                res.Sig = tmp.Sig;
                res.Longest = tmp.Longest;
                res.KindName = tmp.KindName;
                res.Started = tmp.Started;
                res.StrideUsed = stride;
                return res;
            }
        }
        if (collectProbe && probeHex != null && span > 0)
        {
            byte[] raw = new byte[(int)Math.Min(0x40, span)];
            if (ReadBytes((long)begin, raw, raw.Length))
                probeHex.AppendLine("HEX " + recordPtr.ToString("X") + " span=" + span + " : " + BitConverter.ToString(raw));
        }
        return res;
    }

    // ============ 主评估 ============

    [HideFromIl2Cpp]
    static string OutboxDirForSave()
    {
        string base0 = DynamicPaConfig.OutboxDir.Value;
        if (string.IsNullOrWhiteSpace(base0)) base0 = DynamicPaConfig.DefaultOutboxRoot();
        return string.IsNullOrEmpty(_saveId) ? Path.Combine(base0, "_pending") : Path.Combine(base0, _saveId);
    }

    // 只给“自己执教的俱乐部”排队；全库模式下也不能把别的队刷满通知。
    static PaToast CreatePaToast(uint uid, PlayerRow row, string pname, string cname, int from, int to,
        string tag, int rated, int minutes, int kind, DateTime date)
    {
        try
        {
            if (from == to || !DynamicPaConfig.FloatBall.Value) return null;
            if (_managedClubUid == 0 || row.ClubUid != _managedClubUid) return null;

            bool story = kind == 3;
            string name = string.IsNullOrEmpty(pname) ? "球员" : pname;
            string club = string.IsNullOrEmpty(cname) ? "本队" : cname;
            int age = AgeOf(row, date);
            string pos = row.BestPosIdx >= 0 && row.BestPosIdx < PositionNames.Length ? PositionNames[row.BestPosIdx] : "?";

            string body;
            if (story)
            {
                body = "以已归档的出场样本复核这次潜力变动，详见球探报告。";
            }
            else if (to > from)
            {
                body = "本月 " + rated + " 场 / " + minutes + " 分钟，表现高于同 CA 区间预期；评估组把潜力上限上调 " + (to - from) + " 点。";
            }
            else
            {
                body = "本月 " + rated + " 场 / " + minutes + " 分钟，表现低于同 CA 区间预期；评估组把潜力上限下调 " + (from - to) + " 点。";
            }

            string key = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + uid + "|" + name;
            PaToast t = new PaToast();
            t.Key = key;
            t.Player = name;
            t.Club = club;
            t.ClubUid = row.ClubUid;
            t.Pos = pos;
            t.Age = age;
            t.Tag = tag ?? "";
            t.From = from;
            t.To = to;
            t.Story = story;
            t.Category = story ? "故事" : (to > from ? "上调" : "下调");
            t.Title = name + (story ? " · " + (string.IsNullOrEmpty(tag) ? "潜力故事" : tag)
                : (to > from ? " · 潜力上调" : " · 潜力下调"));
            t.Meta = club + " · " + pos + (age >= 0 ? " · " + age + " 岁" : "");
            t.Body = body;

            return t;
        }
        catch { }
        return null;
    }

    static bool IsSameLoadedGame(ulong ui, ulong loads, DateTime day, ulong previousUi, ulong previousLoads, DateTime previousDay)
    {
        return ui != 0 && ui == previousUi && loads != 0 && loads == previousLoads && day >= previousDay;
    }

    static bool Evaluate(string monthKey, bool baselineOnly, bool writes, int epoch)
    {
        if (!IsCareerEpoch(epoch)) return false;
        long module = ModuleBase();
        if (module == 0) return false;

        ulong begin = ReadU64(module + PlayerArrayPair);
        ulong end = ReadU64(module + PlayerArrayPair + 8);
        if (begin == 0 || end <= begin || (end - begin) % 8 != 0)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 球员数组无效，保持基准待重试。");
            return false;
        }
        ulong count = (end - begin) / 8;
        if (count > 200000 || count == 0)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 球员数组异常 (" + count + ")，保持基准待重试。");
            return false;
        }

        DateTime now;
        if (!TryReadDate(out now)) return false;
        if (now.Year < 2020)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 日期尚未进入存档，保持基准待重试。");
            return false;
        }

        int scope = DynamicPaConfig.OnlyManagedClub.Value ? 1 : 0;
        bool scopeChanged = false;
        if (_snapshotScope != scope)
        {
            _snapshotScope = scope;
            baselineOnly = true;
            scopeChanged = true;
        }
        uint managedClubForEval = _managedClubUid;
        if (scope == 1 && managedClubForEval == 0) return false;

        var compCache = new Dictionary<uint, CompInfo>();
        Dictionary<uint, PaStoryRules.Episode[]> evidence = baselineOnly || !DynamicPaConfig.ObserveStories.Value
            ? new Dictionary<uint, PaStoryRules.Episode[]>() : ReadStoryEvidence(now);
        var storyObservations = new List<string>();
        var leagues = new Dictionary<uint, LeagueStat>();
        LeagueStat globalPool = new LeagueStat();
        var injuryProbeHex = new StringBuilder();
        var positionProbe = new StringBuilder();
        var divisionProbe = new StringBuilder();
        var injuryProbe = new StringBuilder();
        int injuryProbeCount = 0;
        int positionProbeCount = 0;
        bool collectProbe = DynamicPaConfig.ProbeEnabled.Value && !_probeDone;

        var outbox = new List<string>();
        var notices = new List<PaToast>();
        var fmt = new List<string>();
        var sb = new StringBuilder();
        Action<uint, PlayerRow, string, string, int, int, double, string, string, double, int, int, int> emit =
            delegate(uint uid, PlayerRow row, string pname, string cname, int from, int to, double sVal, string tag, string text, double conf, int rated, int minutes, int kind)
        {
            sb.Length = 0;
            sb.Append("{\"date\":\"").Append(now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            sb.Append("\",\"uid\":").Append(uid);
            sb.Append(",\"name\":\"").Append(JsonEsc(pname)).Append('"');
            sb.Append(",\"club\":\"").Append(JsonEsc(cname)).Append('"');
            sb.Append(",\"club_uid\":").Append(row.ClubUid);
            sb.Append(",\"comp\":\"").Append(JsonEsc(CompNameOf(compCache, row.CompetitionUid))).Append('"');
            sb.Append(",\"age\":").Append(AgeOf(row, now));
            sb.Append(",\"pos\":\"").Append(row.BestPosIdx >= 0 && row.BestPosIdx < PositionNames.Length ? PositionNames[row.BestPosIdx] : "?").Append('"');
            sb.Append(",\"pa_from\":").Append(from);
            sb.Append(",\"pa_to\":").Append(to);
            sb.Append(",\"tag\":\"").Append(JsonEsc(tag)).Append('"');
            sb.Append(",\"s\":").Append(sVal.ToString("0.00", CultureInfo.InvariantCulture));
            sb.Append(",\"kind\":").Append(kind);
            sb.Append(",\"conf\":").Append(conf.ToString("0.00", CultureInfo.InvariantCulture));
            sb.Append(",\"n\":").Append(rated);
            sb.Append(",\"min\":").Append(minutes);
            sb.Append(",\"text\":\"").Append(JsonEsc(text)).Append("\"}");
            outbox.Add(sb.ToString());
            fmt.Add(now.ToString("MM-dd", CultureInfo.InvariantCulture) + "  " + (to > from ? "↑" : (to < from ? "↓" : "=")) + "  "
                + pname + "（" + cname + "）  PA " + from + "→" + to + "  " + tag);
            PaToast notice = CreatePaToast(uid, row, pname, cname, from, to, tag, rated, minutes, kind, now);
            if (notice != null) notices.Add(notice);
        };

        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: eval start month=" + monthKey + " baseline=" + baselineOnly + " writes=" + writes);
        if (baselineOnly) _saveReady = false;

        int scanned = 0;
        var all = new List<PlayerRow>(4096);
        var seen = new HashSet<uint>();
        var fp = new StringBuilder();
        int fpN = 0;
        for (ulong i = 0; i < count; i++)
        {
            ulong p = ReadU64((long)begin + (long)i * 8);
            if (p == 0) continue;
            scanned++;
            PlayerRow row;
            if (!TryReadPlayer(p, out row, compCache, divisionProbe, collectProbe)) continue;
            if (!seen.Add(row.Uid)) continue;
            if (row.TeamKind != 0) continue;
            if (row.ClubUid == 0 || row.CompetitionUid == 0) continue;

            if (fpN < 24) { fp.Append(row.Uid.ToString(CultureInfo.InvariantCulture)).Append(','); fpN++; }

            // 联赛回归样本（赛季累计平均评分 vs CA）
            if (row.Rated >= DynamicPaConfig.MinRated.Value && row.Minutes >= DynamicPaConfig.MinMinutes.Value && row.RatingSum > 0)
            {
                double avg = row.RatingSum / 10.0 / row.Rated;
                LeagueStat st;
                if (!leagues.TryGetValue(row.CompetitionUid, out st)) { st = new LeagueStat(); leagues[row.CompetitionUid] = st; }
                AccumRegression(st, row.Ca, avg);
                AccumRegression(globalPool, row.Ca, avg);
            }

            if (collectProbe && row.InjActive && injuryProbeCount < 40)
            {
                injuryProbeCount++;
                injuryProbe.AppendLine("uid=" + row.Uid + " name=" + LazyName(ref row) + " kind=" + row.InjKindName + " started=" + row.InjStarted
                    + " longest=" + row.InjLongest + "d stride=" + row.InjStride);
            }
            if (collectProbe && positionProbeCount < 40)
            {
                positionProbeCount++;
                positionProbe.AppendLine("uid=" + row.Uid + " name=" + LazyName(ref row) + " ca=" + row.Ca + " pa=" + row.Pa
                    + " pos=" + (row.BestPosIdx >= 0 ? PositionNames[row.BestPosIdx] + "(" + row.BestPosRating + ")" : "?")
                    + " P=" + row.StyleP.ToString("0.00") + " T=" + row.StyleT.ToString("0.00"));
            }

            all.Add(row);
        }

        // 写入优先级预排序：不再按球员数组顺序吃满 300 人上限。
        // 先让有余额、年轻高出场、复出窗口、下调需求的人排在前面。
        var priority = new Dictionary<uint, double>(all.Count);
        lock (Gate)
        {
            for (int i = 0; i < all.Count; i++)
            {
                PlayerRow pr = all[i];
                Snapshot os;
                bool has = _snapshots.TryGetValue(pr.Uid, out os);
                double p = has ? Math.Abs(os.Balance) * 100.0 : 0.0;
                if (has && os.DecCount > 0) p += 15.0;
                if (has && os.InjWasLong && !string.IsNullOrEmpty(os.ComebackEnd)) p += 70.0;
                if (pr.Rated >= 20 && AgeOf(pr, now) <= 23) p += 80.0;
                if (pr.Pa - pr.Ca <= 4) p -= 30.0;
                p += Math.Min(20, pr.Rated) * 0.2;
                priority[pr.Uid] = p;
            }
        }
        all.Sort(delegate(PlayerRow a, PlayerRow b)
        {
            double pa, pb;
            priority.TryGetValue(a.Uid, out pa);
            priority.TryGetValue(b.Uid, out pb);
            int c = pb.CompareTo(pa);
            if (c != 0) return c;
            return a.Uid.CompareTo(b.Uid);
        });

        if (!IsCareerEpoch(epoch)) return false;
        if (baselineOnly && string.IsNullOrEmpty(_baselineGameDate))
        {
            _baselineGameDate = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 基准日=" + _baselineGameDate + "；首次只记录基准，不写 PA、不生成邮件。");
        }

        // 探针落盘
        if (collectProbe)
        {
            try
            {
                string pdir = DynamicPaConfig.ProbeDir.Value;
                Directory.CreateDirectory(pdir);
                string stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(pdir, "positions-" + stamp + ".log"), positionProbe.ToString(), Encoding.UTF8);
                File.WriteAllText(Path.Combine(pdir, "divisions-" + stamp + ".log"), divisionProbe.ToString(), Encoding.UTF8);
                File.WriteAllText(Path.Combine(pdir, "injuries-" + stamp + ".log"), injuryProbe.ToString(), Encoding.UTF8);
                if (_dobProbe.Length > 0)
                    File.WriteAllText(Path.Combine(pdir, "dob-" + stamp + ".log"), _dobProbe.ToString(), Encoding.UTF8);
                if (injuryProbeHex.Length > 0)
                    File.WriteAllText(Path.Combine(pdir, "injury-hex-" + stamp + ".log"), injuryProbeHex.ToString(), Encoding.UTF8);
                DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA PROBE: 探针样本已写入 " + pdir + "（本存档只采一次）。");
            }
            catch (Exception ex) { DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA PROBE: 写探针失败 " + ex.Message); }
            _probeDone = true;
        }

        int targets = 0, proposals = 0, written = 0;
        int maxWrites = Math.Max(0, DynamicPaConfig.MaxWritesPerRun.Value);
        int seasonKey = now.Month >= 7 ? now.Year : now.Year - 1;
        var next = new Dictionary<uint, Snapshot>();
        int budgetLogged = 0;
        int rebasedSamples = 0;
        int sampleDay = (int)(now.Date.Ticks / TimeSpan.TicksPerDay);

        foreach (var rawRow in all)
        {
            PlayerRow row = rawRow;
            if (scope == 1 && row.ClubUid != managedClubForEval) continue;
            // 传奇补丁 UID 段不参与 PA 浮动，避免生日不可读被当成 14 岁压低。
            if (row.Uid >= LegendUidMin && row.Uid <= LegendUidMax) continue;

            LeagueStat lg;
            leagues.TryGetValue(row.CompetitionUid, out lg);
            int leagueN = lg != null ? lg.N : 0;
            if (leagueN > 0 && leagueN < DynamicPaConfig.MinPeerCount.Value) continue;
            targets++;

            Snapshot old;
            bool hasOld;
            lock (Gate) { hasOld = _snapshots.TryGetValue(row.Uid, out old); }
            bool newPlayer = !hasOld;
            if (newPlayer) old = new Snapshot { Uid = row.Uid, SeasonKey = seasonKey };
            if (old.SeasonKey != seasonKey)
            {
                old.SeasonGain = 0;
                old.SeasonLoss = 0;
                old.SeasonKey = seasonKey;
                old.StorySeason = seasonKey;
                old.StoryMask = 0;
            }

            int dMinutes = row.Minutes - old.Minutes;
            int dRating = row.RatingSum - old.RatingSum;
            int dRated = row.Rated - old.Rated;
            bool hasStatsWindow = !newPlayer && row.StatsRead && old.StatsDay > 0
                && IsPossibleStatsDelta(sampleDay - old.StatsDay, dRated, dMinutes, dRating);
            if (!hasStatsWindow)
            {
                if (!baselineOnly && !newPlayer) rebasedSamples++;
                dMinutes = dRating = dRated = 0;
                old.NegStreak = 0;
                old.NegRatedAcc = 0;
            }

            int age = AgeOf(row, now);
            if (age < 0) continue;
            double monthAvg = dRated > 0 ? dRating / 10.0 / dRated : 0.0;

            // 伤病状态推进（先于叙事判定，供沉寂爆发使用）
            long prevSig = old.InjSigField;
            if (row.InjSig != 0)
            {
                if (row.InjSig != prevSig)
                {
                    old.InjSigField = row.InjSig;
                    old.InjWasLong = row.InjLongest >= 120;
                    old.InjLongestField = row.InjLongest;
                }
                else if (row.InjLongest >= 120)
                {
                    old.InjWasLong = true;
                }
            }
            else if (prevSig != 0)
            {
                if (old.InjWasLong && string.IsNullOrEmpty(old.ComebackEnd))
                    old.ComebackEnd = now.AddDays(90).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                old.InjSigField = 0;
            }

            // E：联赛回归（不足回退全池）
            double slope, intercept;
            bool regOk;
            SolveRegression(lg, DynamicPaConfig.EMinSamples.Value, out slope, out intercept, out regOk);
            if (!regOk)
            {
                SolveRegression(globalPool, DynamicPaConfig.EMinSamples.Value, out slope, out intercept, out regOk);
            }
            double expected = intercept + slope * row.Ca;
            double s = monthAvg - expected;

            double m = Revisability(age, row);

            // v2.4 证据分层：场次/分钟决定置信度，先收缩再进余额
            double conf = SampleConfidence(dRated, dMinutes);
            double shrink = dRated / (double)(dRated + Math.Max(1, DynamicPaConfig.SampleK.Value));
            double sAdj = s * shrink;
            bool hasSample = dRated >= DynamicPaConfig.MinRated.Value
                && dMinutes >= DynamicPaConfig.MinMinutes.Value
                && dRated > 0;
            // 基准月只记录赛季起点，不把“基准之前”的赛季表现算成可消费余额。
            // 否则 8 月基准里已经踢过的比赛会在 9 月变成凭空出现的 +1。
            if (!baselineOnly && hasSample)
            {
                double r = Clamp(6.0 * sAdj * m, -0.5, 1.5);
                old.Balance = Clamp(old.Balance + r, -3.0, 3.0);
            }

            bool cooldownOk = CooldownOk(old.LastWriteDate, now, DynamicPaConfig.CooldownDays.Value);
            bool locked = !string.IsNullOrEmpty(old.LockUntil) && ParseDate(old.LockUntil) > now;
            bool nearCeiling = row.Pa - row.Ca <= 4;

            int regular = 0;
            string storyTag = "";
            if (!baselineOnly && hasStatsWindow && hasSample && conf >= 0.5 && !locked && cooldownOk)
            {
                int tier = PaStep(old.Balance, sAdj, conf, dRated, dMinutes);
                if (sAdj > 0.05 && old.Balance >= tier && (!nearCeiling || s >= 0.8))
                {
                    regular = LimitStep(tier, DynamicPaConfig.MaxGainPerSeason.Value - old.SeasonGain,
                        DynamicPaConfig.CareerMaxGain.Value - old.CareerGain, 200 - row.Pa);
                }
                else if (sAdj < -0.05 && old.Balance <= -tier
                    && old.Balance <= -Math.Max(1.0, DynamicPaConfig.DownBalanceGate.Value)
                    && DynamicPaConfig.AllowDecrease.Value && age >= 18 && !row.InjActive
                    && (string.IsNullOrEmpty(old.ComebackEnd) || ParseDate(old.ComebackEnd) <= now))
                {
                    regular = -LimitStep(tier, DynamicPaConfig.MaxLossPerSeason.Value - old.SeasonLoss,
                        row.Pa - row.Ca - 5, row.Pa - 1);
                }
            }

            if (!baselineOnly && evidence.TryGetValue(row.Uid, out var episodes))
            {
                var protection = new PaStoryRules.Protection(age, locked, !cooldownOk, row.InjActive
                    || !string.IsNullOrEmpty(old.ComebackEnd) && ParseDate(old.ComebackEnd) > now,
                    DynamicPaConfig.AllowDecrease.Value, old.StorySeason == seasonKey ? old.StoryMask : 0,
                    old.StoryMask == 0 ? default : ParseDate(old.LastWriteDate));
                ObserveStoryComparison(episodes, protection, now, ParseDate(_baselineGameDate), regular,
                    row.Pa - row.Ca, old, row.Pa, written < maxWrites, storyObservations);
            }

            int applied = 0;
            if (writes && written < maxWrites && regular != 0 && TryWritePa(row, row.Pa + regular, epoch))
            {
                applied = regular;
                written++;
                old.Balance -= applied;
                old.LastWriteDate = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                old.ArrowDir = Math.Sign(applied);
                old.ArrowDate = old.LastWriteDate;
                if (applied > 0)
                {
                    storyTag = "稳定成长";
                    old.SeasonGain += applied;
                    old.CareerGain += applied;
                }
                else
                {
                    storyTag = "表现回落";
                    old.SeasonLoss -= applied;
                    old.DecCount++;
                    ApplyLock(ref old, age, now);
                }
            }

            // 转会/层级历史更新（所有路径都执行）
            if (row.CompetitionUid != old.CurCompUid)
            {
                if (old.CurCompUid != 0)
                {
                    old.PrevCompUid = old.CurCompUid;
                    old.PrevDivLevel = old.CurDivLevel;
                    old.MonthsInPrevComp = old.MonthsInComp;
                }
                old.CurCompUid = row.CompetitionUid;
                old.CurDivLevel = row.DivLevel;
                old.MonthsInComp = 1;
            }
            else
            {
                old.MonthsInComp++;
            }

            int newPa = row.Pa + applied;

            if (applied != 0)
            {
                proposals++;
                int paBefore = row.Pa;
                string pname = LazyName(ref row);
                string cname = LazyClub(ref row);
                if (_storiesThisSession < 12)
                {
                    DynamicPaPlugin.Sink.LogInfo(string.Format(
                        "DYNAMIC PA {0}: uid={1} name={2} club={3} comp={4}(D{5}) pa={6}->{7} S={8:0.00} m={9:0.00} bal={10:0.00} n={11} min={12} conf={13:0.00} age={14} pos={15} tag={16}",
                        writes ? "WRITE" : "PREVIEW", row.Uid, pname, cname, CompNameOf(compCache, row.CompetitionUid), row.DivLevel,
                        paBefore, newPa, s, m, old.Balance, dRated, dMinutes, conf, age,
                        row.BestPosIdx >= 0 ? PositionNames[row.BestPosIdx] : "?", storyTag));
                }
                if (DynamicPaConfig.MailOutbox.Value && storyTag.Length > 0)
                {
                    emit(row.Uid, row, pname, cname, paBefore, newPa, s, storyTag, "",
                        conf, dRated, dMinutes, 2);
                    _outboxThisSession++;
                }
                _storiesThisSession++;
            }
            // 快照推进
            old.Minutes = row.Minutes;
            old.RatingSum = row.RatingSum;
            old.Rated = row.Rated;
            old.StatsDay = row.StatsRead ? sampleDay : 0;
            old.Pa = applied != 0 ? newPa : row.Pa;
            next[row.Uid] = old;
        }

        lock (CareerLock)
        {
        if (!IsCareerEpoch(epoch)) return false;
        if (scope == 1 && managedClubForEval != _managedClubUid) return false;
        lock (Gate)
        {
            foreach (var entry in _snapshots)
            {
                if (next.ContainsKey(entry.Key)) continue;
                Snapshot saved = entry.Value;
                if (saved.SeasonGain == 0 && saved.SeasonLoss == 0 && saved.CareerGain == 0 && saved.DecCount == 0)
                    continue;
                // 暂时不在评估范围内的球员仍保留用过的配额及锁定；重返范围时补采样。
                saved.StatsDay = 0;
                saved.Balance = 0;
                next[entry.Key] = saved;
            }
            _snapshots.Clear();
            foreach (var kv in next) _snapshots[kv.Key] = kv.Value;
        }
        if (baselineOnly) _baselineMonth = monthKey;
        if (!SaveSnapshot(monthKey)) return false;
        _saveReady = true;
        _scoutPageDirty = true;
        if (!baselineOnly && DynamicPaConfig.ObserveStories.Value)
            PublishStoryComparison(monthKey, now, evidence.Count, storyObservations);

        // 邮件暂存落盘
        if (outbox.Count > 0)
        {
            try
            {
                string odir = OutboxDirForSave();
                Directory.CreateDirectory(odir);
                string file = Path.Combine(odir, monthKey + ".jsonl");
                File.AppendAllLines(file, outbox, Encoding.UTF8);
                PublishPaToastBatch(notices);
                _lastOutboxLines = fmt.Count > 0
                    ? string.Join("\n", fmt.ToArray(), Math.Max(0, fmt.Count - 3), Math.Min(3, fmt.Count))
                    : "";
                DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA MAIL: " + outbox.Count + " 条叙事邮件已暂存到 " + file + "（二期接入收件箱）。");
            }
            catch (Exception ex)
            {
                DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA MAIL: 写暂存失败 " + ex.Message);
            }
        }

        }

        DynamicPaPlugin.Sink.LogInfo(string.Format(
            "DYNAMIC PA EVAL: {0} scanned={1} eligible={2} targets={3} proposals={4} written={5} stories={6} mode={7} date={8:yyyy-MM-dd} rebased={9}",
            monthKey, scanned, all.Count, targets, proposals, written, storyObservations.Count,
            writes ? "WRITE" : "PREVIEW", now, rebasedSamples));
        _writesThisSession += written;
        return true;
    }

    static Dictionary<uint, PaStoryRules.Episode[]> ReadStoryEvidence(DateTime today)
    {
        try { return PaStoryEvidenceFile.Read(OutboxDirForSave(), _saveId, today); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Text.Json.JsonException)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA STORY: 未加载比赛情报：" + ex.Message);
            return new Dictionary<uint, PaStoryRules.Episode[]>();
        }
    }

    static void ObserveStoryComparison(PaStoryRules.Episode[] episodes, PaStoryRules.Protection protection,
        DateTime today, DateTime baseline, int regular, int paGap, Snapshot old, int pa, bool budgetAvailable,
        List<string> observations)
    {
        int strongestUp = 0, strongestDown = 0;
        var accepted = new List<PaStoryRules.Decision>();
        foreach (var episode in episodes)
        {
            var result = PaStoryRules.Decide(episode, today, baseline, protection);
            if (result is not PaStoryRules.Decision candidate) continue;
            accepted.Add(candidate);
            strongestUp = Math.Max(strongestUp, candidate.Step);
            strongestDown = Math.Min(strongestDown, candidate.Step);
        }
        if (accepted.Count == 0) return;

        bool conflict = strongestUp > 0 && strongestDown < 0;
        int story = 0;
        if (budgetAvailable && !conflict)
        {
            if (strongestUp > 0)
                story = LimitStep(strongestUp, DynamicPaConfig.MaxGainPerSeason.Value - old.SeasonGain,
                    DynamicPaConfig.CareerMaxGain.Value - old.CareerGain, 200 - pa);
            else if (strongestDown < 0)
                story = -LimitStep(-strongestDown, DynamicPaConfig.MaxLossPerSeason.Value - old.SeasonLoss, paGap - 5, pa - 1);
        }
        int comparison = conflict || !budgetAvailable ? 0 : PaStoryRules.CompareWithRegular(regular, story);
        foreach (var candidate in accepted)
        {
            observations.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7}\t{8}\t{9}\t{10}", episodes[0].Player, candidate.Kind,
                candidate.Step, candidate.Games, candidate.Minutes, candidate.Days, candidate.FirstMatch, candidate.LastMatch,
                regular, comparison, conflict ? "opposed" : "review"));
        }
    }

    static void PublishStoryComparison(string month, DateTime date, int evaluatedPlayers, List<string> observations)
    {
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA STORY: " + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            + " 载入情报球员=" + evaluatedPlayers + " 通过故事门槛=" + observations.Count + "，对照观察。");
        if (evaluatedPlayers == 0) return;
        try
        {
            string folder = OutboxDirForSave();
            Directory.CreateDirectory(folder);
            var rows = new List<string>(observations.Count + 1)
            {
                "uid\tstory\tproposed\tmatches\tminutes\tdays\tfirstMatch\tlastMatch\tregular\tcomparison\tstatus"
            };
            rows.AddRange(observations);
            PaSnapshotFile.Publish(Path.Combine(folder, "story-shadow-" + month + ".tsv"), rows);
        }
        catch (IOException ex) { DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA STORY: 对照无法保存：" + ex.Message); }
        catch (UnauthorizedAccessException ex) { DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA STORY: 对照无法保存：" + ex.Message); }
    }

    // 统计槽可能跨赛季换表，读不到时也不能沿用过期基准。跳过失真的增量并重建基准。
    static bool IsPossibleStatsDelta(int days, int rated, int minutes, int ratingSum)
    {
        if (days < 1 || days > 45) return false;
        return rated >= 0 && rated <= days && minutes >= 0 && minutes <= days * 120
            && ratingSum >= rated * 10 && ratingSum <= rated * 100;
    }

    // 样本置信度：4 场/270 分钟约 0.5；8 场/540 分钟满
    static double SampleConfidence(int rated, int minutes)
    {
        double r = Math.Min(1.0, rated / 8.0);
        double m = Math.Min(1.0, minutes / 540.0);
        return Clamp(Math.Sqrt(Math.Max(0.0, r * m)), 0.25, 1.0);
    }

    // 单月写入档位：余额 + 收缩后的偏离 + 证据门槛
    static int PaStep(double balance, double sAdj, double conf, int rated, int minutes)
    {
        double b = Math.Abs(balance);
        double e = Math.Abs(sAdj);

        if (balance > 0 && b >= 3.0 && e >= 1.3
            && conf >= 0.80 && rated >= DynamicPaConfig.ConfirmRated3.Value
            && minutes >= DynamicPaConfig.ConfirmMinutes3.Value)
            return 3;

        if (balance > 0 && b >= 2.0 && e >= 0.8
            && conf >= 0.60 && rated >= DynamicPaConfig.ConfirmRated2.Value
            && minutes >= DynamicPaConfig.ConfirmMinutes2.Value)
            return 2;

        if (balance < 0 && b >= 2.0 && e >= 1.0
            && conf >= 0.70 && rated >= DynamicPaConfig.DownRated2.Value
            && minutes >= DynamicPaConfig.DownMinutes2.Value)
            return 2;

        return 1;
    }

    static int LimitStep(int tier, int seasonRemaining, int secondaryRemaining, int abilityRemaining)
    {
        return Math.Max(0, Math.Min(tier, Math.Min(seasonRemaining, Math.Min(secondaryRemaining, abilityRemaining))));
    }

    static void ApplyLock(ref Snapshot st, int age, DateTime now)
    {
        int days = age <= DynamicPaConfig.LockYoungAgeMax.Value
            ? DynamicPaConfig.LockYoungDays.Value
            : DynamicPaConfig.LockAdultDays.Value;
        st.LockUntil = now.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    static double Revisability(int age, PlayerRow row)
    {
        double posShift = 0.0, styleShift = 0.0;
        if (DynamicPaConfig.UsePositionCurve.Value && row.BestPosIdx >= 0 && row.BestPosIdx < PositionShifts.Length)
            posShift = PositionShifts[row.BestPosIdx];
        if (DynamicPaConfig.UseStyleCurve.Value) styleShift = row.StyleShift;
        return Clamp(CurveLookup(Math.Max(14, age - posShift - styleShift)), 0.25, 1.0);
    }

    static double CurveLookup(double effAge)
    {
        if (effAge <= CurveAge[0]) return CurveVal[0];
        for (int i = 1; i < CurveAge.Length; i++)
        {
            if (effAge <= CurveAge[i])
            {
                double t = (effAge - CurveAge[i - 1]) / (CurveAge[i] - CurveAge[i - 1]);
                return CurveVal[i - 1] + (CurveVal[i] - CurveVal[i - 1]) * t;
            }
        }
        return CurveVal[CurveVal.Length - 1];
    }

    static string CompNameOf(Dictionary<uint, CompInfo> cache, uint uid)
    {
        CompInfo ci;
        if (cache != null && cache.TryGetValue(uid, out ci) && ci.Name.Length > 0) return ci.Name;
        return "联赛" + uid;
    }

    static string JsonEsc(string s)
    {
        return PaMailArchive.EscapeJsonString(s);
    }

    static DateTime ParseDate(string s)
    {
        DateTime d;
        if (DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
        return DateTime.MinValue;
    }

    static bool CooldownOk(string lastDate, DateTime now, int days)
    {
        if (days <= 0 || string.IsNullOrEmpty(lastDate)) return true;
        DateTime last = ParseDate(lastDate);
        if (last == DateTime.MinValue) return true;
        return (now.Date - last.Date).TotalDays >= days;
    }

    // ============ 球员读取 ============

    [HideFromIl2Cpp]
    static bool TryReadPlayer(ulong p, out PlayerRow row, Dictionary<uint, CompInfo> compCache, StringBuilder divisionProbe, bool collectProbe)
    {
        row = default(PlayerRow);
        byte[] block = new byte[PlayerBlockSize];
        if (!ReadBytes((long)p, block, block.Length)) return false;

        uint uid = BitConverter.ToUInt32(block, PlayerUid);
        if (uid == 0) return false;

        int ca = BitConverter.ToUInt16(block, PlayerCa);
        int paRaw = BitConverter.ToInt16(block, PlayerPa);
        int pa = paRaw;
        if (!ValidAbility(ca, pa)) return false;

        ulong teamPtr = BitConverter.ToUInt64(block, PlayerTeam);
        if (teamPtr == 0) return false;

        byte[] team = new byte[0xB8];
        if (!ReadBytes((long)teamPtr, team, team.Length)) return false;
        int teamKind = team[TeamKind];
        ulong clubPtr = BitConverter.ToUInt64(team, TeamClub);
        if (clubPtr == 0) return false;

        byte[] club = new byte[0x100];
        if (!ReadBytes((long)clubPtr, club, club.Length)) return false;
        uint clubUid = BitConverter.ToUInt32(club, ClubUid);
        if (clubUid == 0) return false;

        ulong compPtr = BitConverter.ToUInt64(team, TeamCompetition);
        uint compUid = 0;
        int divLevel = 0;
        string compName = "";
        if (compPtr != 0)
        {
            compUid = ReadU32((long)compPtr + CompetitionUid);
            if (compUid != 0)
            {
                CompInfo ci;
                if (!compCache.TryGetValue(compUid, out ci))
                {
                    ci = new CompInfo();
                    ci.Name = ReadFMString(ReadU64((long)compPtr + CompName)) ?? "";
                    ci.DivLevel = ReadU8((long)compPtr + CompDivLevel);
                    compCache[compUid] = ci;
                    if (collectProbe && divisionProbe.Length < 16000)
                        divisionProbe.AppendLine("comp=" + compUid + " div=" + ci.DivLevel + " name=" + ci.Name);
                }
                divLevel = ci.DivLevel;
                compName = ci.Name;
                if (divLevel < 0 || divLevel > 30) divLevel = 0;
            }
        }

        int minutes = 0, ratingSum = 0, rated = 0;
        bool statsRead = false;
        ulong container = BitConverter.ToUInt64(block, PlayerStatsContainer);
        if (container != 0)
        {
            ulong statPtr = ReadU64((long)container + StatsOverallSlot);
            if (statPtr != 0)
            {
                byte[] stat = new byte[StatsBlockSize];
                if (ReadBytes((long)statPtr, stat, stat.Length))
                {
                    ratingSum = BitConverter.ToUInt16(stat, 8);
                    minutes = BitConverter.ToUInt16(stat, 10);
                    rated = stat[14];
                    statsRead = true;
                }
            }
        }

        // 生日（含 player-coach 位移双候选投票 + 原始字节探针 + 0x310 指针解引用探测）
        if (collectProbe && _dobProbeCount < 40)
        {
            _dobProbeCount++;
            ulong p310 = 0x310 + 8 <= block.Length ? BitConverter.ToUInt64(block, 0x310) : 0;
            string s310 = null;
            byte[] t310 = new byte[24];
            bool tOk = false;
            if (p310 > 0x10000)
            {
                s310 = ReadFMString(p310);
                if (string.IsNullOrEmpty(s310)) s310 = ReadFMStringU16(p310);
                tOk = ReadBytes((long)p310, t310, t310.Length);
            }
            _dobProbe.AppendLine("uid=" + uid
                + " dob310=" + (0x310 + 4 <= block.Length ? BitConverter.ToUInt32(block, 0x310).ToString("X8") : "????????")
                + " dob2B8=" + (0x2B8 + 4 <= block.Length ? BitConverter.ToUInt32(block, 0x2B8).ToString("X8") : "????????")
                + " bytes310=" + (0x310 + 4 <= block.Length ? BitConverter.ToString(block, 0x310, 4) : "??")
                + " bytes2B8=" + (0x2B8 + 4 <= block.Length ? BitConverter.ToString(block, 0x2B8, 4) : "??")
                + " ydy=" + (0x310 + 2 <= block.Length ? BitConverter.ToUInt16(block, 0x310).ToString() : "?")
                + " yr=" + (0x312 + 2 <= block.Length ? BitConverter.ToUInt16(block, 0x312).ToString() : "?")
                + " ptr310=" + p310.ToString("X")
                + " str310=" + (s310 == null ? "null" : "\"" + s310 + "\"")
                + (tOk ? " t310=" + BitConverter.ToString(t310) : ""));
        }
        if (!_dobResolved && _dobScanned < 400)
        {
            int[] cands = { PlayerDob, PlayerDobAlt };
            for (int ci2 = 0; ci2 < cands.Length; ci2++)
            {
                int off = cands[ci2];
                if (off + 4 <= block.Length)
                {
                    int y = BitConverter.ToUInt16(block, off);
                    int mm = block[off + 2];
                    int dd = block[off + 3];
                    if (y >= 1975 && y <= 2012 && mm >= 1 && mm <= 12 && dd >= 1 && dd <= 31)
                    {
                        int c;
                        _dobVotes.TryGetValue(off, out c);
                        _dobVotes[off] = c + 1;
                    }
                }
            }
            _dobScanned++;
            if (_dobScanned >= 400)
            {
                int best = -1, bestCount = 0;
                foreach (var kv in _dobVotes)
                {
                    if (kv.Value > bestCount) { bestCount = kv.Value; best = kv.Key; }
                }
                _dobResolved = true;
                _dobOffset = bestCount >= 200 ? best : PlayerDob;
                DynamicPaPlugin.Sink.LogInfo(string.Format(
                    "DYNAMIC PA: DOB offset {0}=0x{1:X} 票数={2}/{3}",
                    bestCount >= 200 ? "已定位" : "未定位，回退默认", _dobOffset, bestCount, _dobScanned));
            }
        }
        int dobOffset = _dobOffset;
        // 2026-12-09 探针实锤：0x310 = u16 年积日(yday) + u16 年份（LE）。如 uid=12315: 86-00-D7-07 → 2007 年第 134 天。
        int dobYday = dobOffset + 2 <= block.Length ? BitConverter.ToUInt16(block, dobOffset) : 0;
        int dobYear = dobOffset + 4 <= block.Length ? BitConverter.ToUInt16(block, dobOffset + 2) : 0;
        int dobMonth = 0, dobDay = 0;
        if (dobYear >= 1970 && dobYear <= 2015 && dobYday >= 1 && dobYday <= 366)
        {
            try
            {
                DateTime d0 = new DateTime(dobYear, 1, 1).AddDays(dobYday - 1);
                dobMonth = d0.Month; dobDay = d0.Day;
            }
            catch { }
        }
        else { dobYear = 0; }

        // 位置：0x150 起 15 字节
        int bestPos = -1, bestPosRating = 0;
        for (int i = 0; i < 15; i++)
        {
            int off = PlayerPositions + i;
            if (off >= block.Length) break;
            int v = block[off];
            if (v >= 1 && v <= 20 && v > bestPosRating) { bestPosRating = v; bestPos = i; }
        }
        if (bestPosRating < 5) { bestPos = -1; bestPosRating = 0; }

        // 属性（原始 0..100，展示 = (raw+2)/5）
        Func<int, double> attr = delegate(int off)
        {
            if (off < 0 || off >= block.Length) return 0.0;
            double raw = block[off];
            if (raw > 100) raw = 100;
            double shown = Math.Floor((raw + 2.0) / 5.0);
            if (shown < 1) shown = 1;
            if (shown > 20) shown = 20;
            return shown / 20.0;
        };
        double pPhys = (attr(0x185) + attr(0x181) + attr(0x18D) + attr(0x186) + attr(0x183) + attr(0x184) + attr(0x191)) / 7.0;
        double tTech = (attr(0x169) + attr(0x166) + attr(0x176) + attr(0x193) + attr(0x171) + attr(0x165) + attr(0x173) + attr(0x170) + attr(0x175)) / 9.0;

        double styleShift = 0.0;
        bool isWide = bestPos == 9 || bestPos == 11 || bestPos == 6 || bestPos == 8;
        double fin = (attr(0x161) + attr(0x173) + attr(0x165) + attr(0x186) + attr(0x183)) / 5.0;
        double spd = (attr(0x160) + attr(0x185) + attr(0x181)) / 3.0;
        if (DynamicPaConfig.UseStyleCurve.Value)
        {
            if ((bestPos == 5 || bestPos == 7 || bestPos == 10) && tTech >= 0.70 && pPhys < 0.60)
                styleShift = 1.0;                                    // 组织核心
            else if (bestPos == 12 && fin >= 0.65 && pPhys < 0.70)
                styleShift = 1.0;                                    // 禁区终结者/目标中锋
            else if (pPhys >= 0.70 && spd >= 0.70 && tTech < 0.65 && (isWide || bestPos == 12))
                styleShift = -1.0;                                   // 速度爆点
        }

        // 伤病
        ulong injPtr = BitConverter.ToUInt64(block, PlayerInjuries);
        bool injActive = false;
        long injSig = 0;
        int injLongest = 0;
        string injKind = "";
        string injStarted = "";
        int injStride = 0;
        if (injPtr != 0)
        {
            InjuryRead ir = ReadInjuries(injPtr, null, collectProbe);
            injActive = ir.Count > 0;
            injSig = ir.Sig;
            injLongest = ir.Longest;
            injKind = ir.KindName;
            injStarted = ir.Started;
            injStride = ir.StrideUsed;
        }

        // 名师高徒的队友 CA 惰性读取标记（评估循环里按需）
        row = new PlayerRow
        {
            Uid = uid,
            Ca = ca,
            Pa = pa,
            TeamKind = teamKind,
            TeamPtr = teamPtr,
            ClubPtr = clubPtr,
            ClubUid = clubUid,
            CompetitionUid = compUid,
            CompPtr = compPtr,
            DivLevel = divLevel,
            DobYear = dobYear,
            DobMonth = dobMonth,
            DobDay = dobDay,
            Minutes = minutes,
            RatingSum = ratingSum,
            Rated = rated,
            StatsRead = statsRead,
            BestPosIdx = bestPos,
            BestPosRating = bestPosRating,
            StyleP = pPhys,
            StyleT = tTech,
            StyleShift = styleShift,
            InjActive = injActive,
            InjSig = injSig,
            InjLongest = injLongest,
            InjKindName = injKind,
            InjStarted = injStarted,
            InjStride = injStride,
            Address = p
        };
        return true;
    }

    [HideFromIl2Cpp]
    static bool TryWritePa(PlayerRow row, int newPa, int epoch)
    {
        lock (CareerLock)
        {
            bool sameClub = !DynamicPaConfig.OnlyManagedClub.Value || _managedClubUid != 0 && row.ClubUid == _managedClubUid;
            return sameClub && ActiveSaveBarrier.State == PaSaveBarrier.Phase.Open
                && IsCareerEpoch(epoch) && TryWriteCurrentCareerPa(row, newPa);
        }
    }

    static bool TryWriteCurrentCareerPa(PlayerRow row, int newPa)
    {
        if (!DynamicPaConfig.EnableWrites.Value) return false;
        if (newPa < 1 || newPa > 200) return false;

        // 写前复核身份、球队、俱乐部和旧 PA；任何一项变化都放弃。
        if (ReadU32((long)row.Address + PlayerUid) != row.Uid) return false;
        if (ReadU64((long)row.Address + PlayerTeam) != row.TeamPtr) return false;
        if (row.ClubPtr != 0 && ReadU32((long)row.ClubPtr + ClubUid) != row.ClubUid) return false;
        ushort old = ReadU16((long)row.Address + PlayerPa);
        if (old != (ushort)row.Pa) return false;
        if (newPa < row.Ca + 5) return false;

        byte[] value = BitConverter.GetBytes((ushort)newPa);
        IntPtr written;
        if (!WriteProcessMemory(Self, (IntPtr)((long)row.Address + PlayerPa), value, (IntPtr)2, out written) || written.ToInt64() != 2)
            return false;

        ushort check = ReadU16((long)row.Address + PlayerPa);
        return check == (ushort)newPa;
    }

    static bool ValidAbility(int ca, int pa)
    {
        return ca >= 0 && ca <= 200 && pa >= 1 && pa <= 200 && ca <= pa + 10;
    }

    static double Clamp(double value, double min, double max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }

    static int AgeOf(PlayerRow row, DateTime now)
    {
        if (row.DobYear <= 1900 || row.DobYear > now.Year) return -1;
        int age = now.Year - row.DobYear;
        int month = row.DobMonth >= 1 && row.DobMonth <= 12 ? row.DobMonth : 7;
        int day = row.DobDay >= 1 && row.DobDay <= 31 ? row.DobDay : 1;
        if (now.Month < month || (now.Month == month && now.Day < day)) age--;
        return Math.Max(0, age);
    }

    static bool TryReadDate(out DateTime date)
    {
        date = default(DateTime);
        long module = ModuleBase();
        if (module == 0) return false;
        uint raw = ReadU32(module + CurrentDate);
        int day = (int)(raw & 0x1FF);
        int year = (int)((raw >> 16) & 0xFFFF);
        if (year < 1900 || year > 2200 || day < 1 || day > 366) return false;
        try
        {
            date = new DateTime(year, 1, 1).AddDays(day - 1);
            return true;
        }
        catch { return false; }
    }

    static ulong ReadLoadCount()
    {
        long module = ModuleBase();
        if (module == 0) return 0;
        ulong ui = ReadU64(module + GameUi);
        if (ui == 0) return 0;
        return ReadU64((long)ui + GameUiLoads);
    }

    // ============ UITK 注入与探针（v2.4：箭头 / 门户报告卡 / 树转储 / 选中球员） ============

    static float _nextUiPoll;
    static bool _uiLogged;
    static string _lastTreeSig = "";
    static int _treeDumpCount;
    static readonly Dictionary<int, uint> _lastSelectedAtOffset = new Dictionary<int, uint>();
    static int _selectedLogLines;
    static readonly HashSet<uint> _knownUids = new HashSet<uint>();
    static bool _knownUidsBuilt;
    static int _uiAttachFails;

    [HideFromIl2Cpp]
    static void UiPoll()
    {
        bool arrows = DynamicPaConfig.UiArrows.Value
            && DynamicPaConfig.SelectedPlayerOffset.Value > 0
            && !string.IsNullOrWhiteSpace(DynamicPaConfig.UiAnchors.Value);
        bool portal = DynamicPaConfig.PortalReport.Value
            && !string.IsNullOrWhiteSpace(DynamicPaConfig.PortalAnchors.Value);
        bool tree = DynamicPaConfig.ProbeUiTree.Value && _scoutPageOpen;
        bool seluid = DynamicPaConfig.ProbeSelectedUid.Value;
        if (!arrows && !portal && !tree && !seluid) return;
        if (Time.unscaledTime < _nextUiPoll) return;
        _nextUiPoll = Time.unscaledTime + Math.Max(0.5f, DynamicPaConfig.UiPollSeconds.Value);

        try
        {
            if (seluid && !_knownUidsBuilt) BuildKnownUids();

            var docs = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            if (docs != null)
            {
                for (int i = 0; i < docs.Length; i++)
                {
                    UIDocument doc = docs[i].Cast<UIDocument>();
                    if (doc == null) continue;
                    VisualElement root = doc.rootVisualElement;
                    if (root == null) continue;
                    if (tree) DumpTree(root);
                    if (arrows) AttachArrows(root);
                    if (portal) AttachPortalReport(root);
                }
            }

            if (seluid) ProbeSelectedUid();
            if (!_uiLogged)
            {
                _uiLogged = true;
                DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: UITK 轮询启动。锚点未校准时箭头/报告卡待机；探针日志见 probe 目录。");
            }
        }
        catch (Exception ex)
        {
            if (_uiAttachFails < 3)
            {
                _uiAttachFails++;
                DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 轮询异常（不影响引擎与写入） " + ex.Message);
            }
        }
    }

    static void BuildKnownUids()
    {
        lock (Gate)
        {
            int c = 0;
            foreach (uint uid in _snapshots.Keys)
            {
                _knownUids.Add(uid);
                if (++c >= 8000) break;
            }
        }
        if (_knownUids.Count > 0) _knownUidsBuilt = true;
    }

    static uint SelectedPlayerUid()
    {
        int off = DynamicPaConfig.SelectedPlayerOffset.Value;
        if (off <= 0) return 0u;
        long mb = ModuleBase();
        if (mb == 0) return 0u;
        uint v = ReadU32(mb + GameUi + off);
        return _knownUids.Contains(v) ? v : 0u;
    }

    static void ProbeSelectedUid()
    {
        long mb = ModuleBase();
        if (mb == 0 || _knownUids.Count == 0) return;
        byte[] block = new byte[0x400];
        if (!ReadBytes(mb + GameUi, block, block.Length)) return;
        for (int off = 0; off + 4 <= block.Length; off += 4)
        {
            uint v = BitConverter.ToUInt32(block, off);
            if (v == 0 || v >= 8000000 || !_knownUids.Contains(v)) continue;
            uint prev;
            bool had = _lastSelectedAtOffset.TryGetValue(off, out prev);
            if (!had || prev != v)
            {
                _lastSelectedAtOffset[off] = v;
                if (_selectedLogLines < 600)
                {
                    _selectedLogLines++;
                    AppendProbe("selected-uid.log", "t=" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                        + " gameui+0x" + off.ToString("X", CultureInfo.InvariantCulture) + " uid=" + v.ToString(CultureInfo.InvariantCulture));
                }
            }
        }
    }

    static void DumpTree(VisualElement root)
    {
        var sb = new StringBuilder();
        WalkTree(root, 0, 12, sb);
        if (sb.Length == 0) return;
        string sig = FnvHash(sb.ToString());
        if (sig == _lastTreeSig) return;
        _lastTreeSig = sig;
        if (_treeDumpCount >= 6) return;
        _treeDumpCount++;
        try
        {
            string pdir = DynamicPaConfig.ProbeDir.Value;
            Directory.CreateDirectory(pdir);
            string file = Path.Combine(pdir, "uitree-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
            File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 可视树已转储 " + file);
        }
        catch { }
    }

    static void WalkTree(VisualElement el, int depth, int maxDepth, StringBuilder sb)
    {
        if (el == null || depth > maxDepth || sb.Length > 70000) return;
        sb.Append(' ', Math.Min(depth, 24) * 2).Append(el.name ?? "");
        sb.Append('\n');
        int n = el.childCount;
        for (int i = 0; i < n; i++) WalkTree(el[i], depth + 1, maxDepth, sb);
    }

    static void AttachArrows(VisualElement root)
    {
        string[] anchors = SplitList(DynamicPaConfig.UiAnchors.Value);
        if (anchors.Length == 0) return;
        uint uid = SelectedPlayerUid();
        if (uid == 0) return;
        Snapshot st;
        bool has;
        lock (Gate) { has = _snapshots.TryGetValue(uid, out st); }
        if (!has || st.ArrowDir == 0) return;
        int found = 0;
        WalkAndAttach(root, 0, 16, anchors, st.ArrowDir, ref found);
    }

    static void WalkAndAttach(VisualElement el, int depth, int maxDepth, string[] anchors, int dir, ref int found)
    {
        if (el == null || depth > maxDepth || found >= 4) return;
        string nm = el.name ?? "";
        foreach (string a in anchors)
        {
            if (a.Length > 0 && nm.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bool exists = false;
                int n = el.childCount;
                for (int i = 0; i < n; i++)
                {
                    if (el[i].name == "dpa-arrow") { exists = true; break; }
                }
                if (!exists)
                {
                    Label lab = new Label();
                    lab.name = "dpa-arrow";
                    lab.text = dir > 0 ? "↑" : "↓";
                    lab.style.color = new StyleColor(dir > 0
                        ? new Color(0.35f, 0.85f, 0.45f, 1f)
                        : new Color(0.9f, 0.35f, 0.3f, 1f));
                    lab.style.fontSize = 11;
                    lab.style.marginLeft = 2f;
                    lab.pickingMode = PickingMode.Ignore;
                    el.Add(lab);
                    found++;
                }
                break;
            }
        }
        int c = el.childCount;
        for (int i = 0; i < c; i++) WalkAndAttach(el[i], depth + 1, maxDepth, anchors, dir, ref found);
    }

    static void AttachPortalReport(VisualElement root)
    {
        string[] anchors = SplitList(DynamicPaConfig.PortalAnchors.Value);
        if (anchors.Length == 0) return;
        List<string> lines = ReadOutboxFormatted(8);
        if (lines.Count == 0) return;
        VisualElement host = FindFirstMatch(root, 0, 14, anchors);
        if (host == null) return;
        int n = host.childCount;
        for (int i = 0; i < n; i++)
        {
            if (host[i].name == "dpa-report") return;
        }
        VisualElement card = new VisualElement();
        card.name = "dpa-report";
        card.style.backgroundColor = new StyleColor(new Color(0.08f, 0.13f, 0.24f, 0.92f));
        card.style.paddingLeft = 8f;
        card.style.paddingRight = 8f;
        card.style.paddingTop = 6f;
        card.style.paddingBottom = 6f;
        card.style.marginBottom = 6f;
        Label title = LText("■ 球探报告 —— 潜力评估组月度变动", 13, false);
        title.style.color = new StyleColor(new Color(0.55f, 0.75f, 1f, 1f));
        card.Add(title);
        foreach (string line in lines)
        {
            Label l = LText(line, 11, false);
            l.style.color = new StyleColor(new Color(0.85f, 0.9f, 1f, 0.95f));
            l.style.whiteSpace = WhiteSpace.Normal;
            card.Add(l);
        }
        host.Insert(0, card);
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 门户报告卡已注入（" + lines.Count + " 条）。");
    }

    static VisualElement FindFirstMatch(VisualElement el, int depth, int maxDepth, string[] anchors)
    {
        if (el == null || depth > maxDepth) return null;
        string nm = el.name ?? "";
        foreach (string a in anchors)
        {
            if (a.Length > 0 && nm.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0) return el;
        }
        int n = el.childCount;
        for (int i = 0; i < n; i++)
        {
            VisualElement r = FindFirstMatch(el[i], depth + 1, maxDepth, anchors);
            if (r != null) return r;
        }
        return null;
    }

    static string[] SplitList(string s)
    {
        if (string.IsNullOrEmpty(s)) return new string[0];
        return s.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
    }
    // ============ 球探报告：F3 小窗口（与游戏内 F6 设置窗口同款独立覆盖层） ============
    static bool _scoutToggleQueued;
    static bool _scoutHideQueued;
    static bool _scoutPageOpen;
    static bool _scoutPageDirty = true;
    static bool _scoutCollapsed;
    static bool _scoutHasBounds;
    static float _scoutWinX, _scoutWinY, _scoutWinW, _scoutWinH;
    static VisualElement _scoutBall;
    static float _scoutBallX, _scoutBallY;
    const float ScoutBallSize = 54f;
    const float ScoutBallEdgeInset = 58f;
    static float _scoutBallMotionX, _scoutBallMotionY;
    static PaToastMotion.Spin _scoutBallSpin;
    static VisualElement _scoutBallFace;
    static VisualElement[] _scoutBallExposure;
    static VisualElement _scoutBallRing;
    static VisualElement _scoutBallArtwork;
    static bool _scoutBallArtworkVisible;
    static float _lastScoutKey = -10f;
    static float _scoutBallBorn;
    static bool _scoutBallHover;
    static bool _scoutBallPressed;
    static bool _scoutBallDragging;
    static float _scoutBallTilt;
    static float _scoutBallLastClickAt = -100f;
    static int _scoutBallLastClickFrame = -1;
    static VisualElement _scoutPage;
    static GameObject _scoutHost;
    static UIDocument _scoutDoc;
    static PanelSettings _scoutPanelSettings;
    static VisualElement _scoutOverlayRoot;
    static int _scoutFails;

    // 任职俱乐部 PA 变化提示卡（仿生活 mod 的右下角通知）
    sealed class PaToast
    {
        public string Key;
        public string Player;
        public string Club;
        public uint ClubUid;
        public string Pos;
        public string Tag;
        public string Category;
        public string Title;
        public string Meta;
        public string Body;
        public int From;
        public int To;
        public int Age;
        public bool Story;
        public bool Preview;
        public string PreviewName;
        public bool RevealLogged;
        public int BatchCount;
        public bool MixedDirections;
    }
    static readonly object _paToastGate = new object();
    static PaToast _paToastPending;
    static int _paToastPendingCount;
    static bool _paToastPendingUp, _paToastPendingDown;
    static VisualElement _paToastCard;
    static PaToast _paToastCurrent;
    static float _paToastBorn, _paToastFrameAt, _paToastRemaining;
    static bool _paToastHover, _paToastFocus;
    static string _pendingMailKey = "";

    static readonly object CareerLock = new object();
    static readonly PaSaveBarrier ActiveSaveBarrier = new PaSaveBarrier();
    static int _careerEpoch;
    static int _preparedEpoch = -1;
    static bool _creatingCareer;
    static bool _loadingCareer;
    static string _requestedLoadPath;
    static string _confirmedCareerKey;
    static string _confirmedCareerPath;
    static string _requestedSavePath;
    static Dictionary<string, string> _beforeSave;

    internal static void InvalidateCareer()
    {
        lock (CareerLock)
        {
            ++_careerEpoch;
            _confirmedCareerKey = null;
            _confirmedCareerPath = null;
            ActiveSaveBarrier.Reset();
            _requestedSavePath = null;
            _beforeSave = null;
            _saveReady = false;
            _creatingCareer = false;
            _loadingCareer = false;
            _requestedLoadPath = null;
            _selectedLoadPath = null;
            _managedClubUid = 0;
            _previousManagedClub = 0;
            _managedClubName = "";
            _managedClubNameKey = null;
            _nextManagedClubRead = 0;
            _managedClubReadWarnings = 0;
            _managedClubUnresolved = 0;
        }
        PaManagedClub.Reset();
        LeaveScoutCareer(IntPtr.Zero);
    }

    internal static void ObserveManagedClubSource()
    {
        ClearManagedClubConfirmation();
        _nextManagedClubRead = 0;
    }

    static void ClearManagedClubConfirmation()
    {
        lock (CareerLock)
        {
            _managedClubUid = 0;
            _managedClubName = "";
            _managedClubNameKey = null;
        }
        ClearPaToasts();
    }

    static void RefreshManagedClub()
    {
        if (Time.unscaledTime < _nextManagedClubRead) return;
        _nextManagedClubRead = Time.unscaledTime + 2f;
        try
        {
            if (!PaManagedClub.TryRead(out uint uid, out string name, out string[] nativeNames))
            {
                if (_managedClubUid != 0) ClearManagedClubConfirmation();
                if (++_managedClubUnresolved == 5)
                    DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 当前教练绑定尚无可核对的俱乐部引用。");
                return;
            }
            string nameKey = string.Join("\u001F", nativeNames);
            bool fromReference = uid != 0;
            if (uid == 0)
            {
                if (_managedClubUid != 0 && _managedClubNameKey == nameKey) return;
                if (_managedClubUid != 0) ClearManagedClubConfirmation();
                uid = ClubUidForVerifiedGameName(nativeNames);
                if (uid == 0)
                {
                    _nextManagedClubRead = Time.unscaledTime + 12f;
                    if (++_managedClubUnresolved <= 3)
                        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 已读取任职名称，俱乐部 UID 尚未唯一确认。" + string.Join(" / ", nativeNames));
                    return;
                }
            }
            if (uid == _managedClubUid && (string.IsNullOrWhiteSpace(name) || name == _managedClubName)) return;
            if (_managedClubUid != 0 && uid != _managedClubUid) ClearManagedClubConfirmation();
            lock (CareerLock)
            {
                if (_previousManagedClub != 0 && _previousManagedClub != uid && DynamicPaConfig.OnlyManagedClub.Value)
                    _needsBaseline = true;
                _previousManagedClub = _managedClubUid = uid;
                _managedClubName = string.IsNullOrWhiteSpace(name) ? "UID " + uid : name;
                _managedClubNameKey = nameKey;
            }
            _managedClubUnresolved = 0;
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 已从当前教练绑定确认任职俱乐部 " + _managedClubName + " (" + uid + ") source=" + (fromReference ? "club_reference" : "unique_club_name"));
        }
        catch (Exception e)
        {
            if (_managedClubUid != 0) ClearManagedClubConfirmation();
            if (_managedClubReadWarnings++ < 3)
                DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 任职俱乐部尚未确认：" + e.Message);
        }
    }

    static uint ClubUidForVerifiedGameName(string[] nativeNames)
    {
        if (nativeNames == null || nativeNames.Length == 0) return 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in nativeNames) names.Add(NormalizeClubName(name));
        long module = ModuleBase();
        if (module == 0) return 0;
        ulong first = ReadU64(module + PlayerArrayPair), last = ReadU64(module + PlayerArrayPair + 8);
        if (first == 0 || last <= first || (last - first) % 8 != 0 || (last - first) / 8 > 200000) return 0;
        var clubs = new HashSet<ulong>();
        var teams = new HashSet<ulong>();
        uint result = 0;
        for (ulong at = first; at < last; at += 8)
        {
            ulong player = ReadU64((long)at);
            ulong team = player == 0 ? 0 : ReadU64((long)player + PlayerTeam);
            if (team == 0 || !teams.Add(team)) continue;
            ulong club = ReadU64((long)team + TeamClub);
            if (club == 0 || !clubs.Add(club)) continue;
            uint uid = ReadU32((long)club + ClubUid);
            if (uid == 0) continue;
            string name = ReadFMString(ReadU64((long)club + ClubName));
            if (string.IsNullOrWhiteSpace(name) || !names.Contains(NormalizeClubName(name))) continue;
            if (result != 0 && result != uid) return 0;
            result = uid;
        }
        return result;
    }

    static string NormalizeClubName(string name)
    {
        const string suffix = "足球俱乐部";
        string text = name.Trim();
        return text.EndsWith(suffix, StringComparison.Ordinal) ? text.Substring(0, text.Length - suffix.Length).TrimEnd() : text;
    }

    internal static bool WatchesCareerSignals()
    {
        return _creatingCareer || _loadingCareer || _beforeSave != null
            || ActiveSaveBarrier.State == PaSaveBarrier.Phase.Saving;
    }

    internal static void ObserveIntro()
    {
        if (_loadingCareer) LeaveScoutCareer(IntPtr.Zero);
        else InvalidateCareer();
    }

    internal static void BeginCreation()
    {
        InvalidateCareer();
        _creatingCareer = true;
    }

    static string SaveFolder()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Sports Interactive", "Football Manager 27", "games");
    }

    static string ResolveNativeSavePath(string path, bool requireExisting)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.Contains("://")) return null;
        path = path.Trim();
        if (!path.EndsWith(".fm", StringComparison.OrdinalIgnoreCase))
        {
            if (!requireExisting) return null;
            path += ".fm";
        }
        try
        {
            path = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(SaveFolder(), path));
            return !requireExisting || File.Exists(path) ? path : null;
        }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    static string NativeSavePath(SI.Core.TypedValue value, bool requireExisting, int depth = 0)
    {
        if (value == null || value.IsNull || depth > 4) return null;
        string type = value.DataType.FullName;
        if (type == "System.String") return ResolveNativeSavePath(value.AsString(), requireExisting);
        if (type == "SI.Core.Record") return NativeSavePathFromRecord(value.Get()?.TryCast<SI.Core.Record>(), requireExisting, depth);
        if (type == "FM.UI.FileBrowserEntryReference")
        {
            var entry = value.Get()?.TryCast<FM.UI.FileBrowserEntryReference>();
            if (entry != null && entry.IsFile)
                return ResolveNativeSavePath(entry.Path, requireExisting)
                    ?? ResolveNativeSavePath(Path.Combine(entry.Path ?? "", entry.Name ?? ""), requireExisting);
        }
        return null;
    }

    static string NativeSavePathFromRecord(SI.Core.Record record, bool requireExisting, int depth = 0)
    {
        if (record == null) return null;
        string candidate = null;
        foreach (var child in record.Values)
        {
            string found = NativeSavePath(child, requireExisting, depth + 1);
            if (found == null) continue;
            if (candidate != null && !string.Equals(found, candidate, StringComparison.OrdinalIgnoreCase)) return null;
            candidate = found;
        }
        return candidate;
    }

    static string _selectedLoadPath;

    internal static void CaptureLoadSelection(SI.Core.Record record)
    {
        _selectedLoadPath = null;
        if (record == null) return;
        string folder = null, filename = null, extension = null;
        var properties = SI.Bindable.Reference.Core.PropertyIdentifierSet.Instance;
        foreach (uint key in record.Keys)
        {
            string name = properties.GetInfo(key)?.Name;
            if (name != "SelectedFolderName" && name != "SelectedFileName" && name != "SelectedFileType") continue;
            var value = record[key];
            if (value == null || value.IsNull) continue;
            if (name == "SelectedFolderName") folder = value.AsString();
            else if (name == "SelectedFileName") filename = value.AsString();
            else extension = value.AsString();
        }
        if (!string.IsNullOrWhiteSpace(filename) && (string.IsNullOrEmpty(extension)
            || string.Equals(extension, ".fm", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, "fm", StringComparison.OrdinalIgnoreCase)))
        {
            _selectedLoadPath = ResolveNativeSavePath(Path.Combine(folder ?? "", filename), true);
        }
        _selectedLoadPath ??= NativeSavePathFromRecord(record, true);
    }


    static string SaveDiskStamp(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length > 0
                ? file.Length.ToString(CultureInfo.InvariantCulture) + "|" + file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)
                : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    static string PersistentCareerKey(string path)
    {
        if (SaveDiskStamp(path) == null) return null;
        return Path.GetFullPath(path).ToUpperInvariant() + "|" + File.GetCreationTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture);
    }

    static Dictionary<string, string> SaveDiskState(string requested)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string dir = string.IsNullOrEmpty(requested) ? SaveFolder() : Path.GetDirectoryName(requested);
        if (!Directory.Exists(dir)) return files;
        foreach (string path in Directory.EnumerateFiles(dir, "*.fm"))
        {
            string stamp = SaveDiskStamp(path);
            if (stamp != null) files[path] = stamp;
        }
        return files;
    }

    internal static void ObserveCareerRequest(uint id, SI.Core.TypedValue value)
    {
        if (id == (uint)FM.GamePlugin.InteropEventIDs.EventFmxLoadGame)
        {
            string selectedPath = _selectedLoadPath;
            InvalidateCareer();
            _loadingCareer = true;
            _requestedLoadPath = selectedPath ?? NativeSavePath(value, true);
            return;
        }
        if (id == (uint)FM.GamePlugin.InteropEventIDs.EventFmxLoadUnsavedGame)
        {
            BeginCreation();
            return;
        }
        if (id != (uint)FM.GamePlugin.InteropEventIDs.EventFmxSaveGame
            || _creatingCareer || _loadingCareer || _scoutCareerPanel == IntPtr.Zero)
            return;
        lock (CareerLock)
        {
            if (_confirmedCareerKey != null)
            {
                string path = null;
                try { path = NativeSavePath(value, false); }
                finally { ActiveSaveBarrier.Begin(_confirmedCareerPath, path, SaveDiskStamp(_confirmedCareerPath)); }
                return;
            }
            _requestedSavePath = NativeSavePath(value, false);
            _beforeSave = SaveDiskState(_requestedSavePath);
        }
    }

    internal static void ObserveCareerResult(uint id, SI.Core.TypedValue value)
    {
        if (id == (uint)FM.GamePlugin.InteropEventIDs.EventFmxNewGameCreated)
        {
            _creatingCareer = false;
            return;
        }
        bool load = id == (uint)FM.GamePlugin.InteropEventIDs.EventFmxLoadedSaveGame;
        if (!load && id != (uint)FM.GamePlugin.InteropEventIDs.EventFmxSaveGameCompleted) return;
        bool failed = value != null && !value.IsNull && value.DataType.FullName == "System.Boolean"
            && value.TryGet<bool>(out bool result) && !result;
        if (!load && _confirmedCareerKey != null)
        {
            lock (CareerLock)
            {
                if (ActiveSaveBarrier.State != PaSaveBarrier.Phase.Saving) return;
                ActiveSaveBarrier.Complete(failed, NativeSavePath(value, false), SaveDiskStamp(_confirmedCareerPath));
                if (ActiveSaveBarrier.State == PaSaveBarrier.Phase.NeedsReload)
                    DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 原生保存身份未对账，暂停 PA 写入；请从明确的文件重新读档。");
            }
            return;
        }
        if (load ? !_loadingCareer : _creatingCareer || _loadingCareer || _scoutCareerPanel == IntPtr.Zero || _confirmedCareerKey != null)
            return;
        if (failed) return;

        string path = load ? _requestedLoadPath ?? NativeSavePath(value, true) : NativeSavePath(value, false) ?? _requestedSavePath;
        if (!load)
        {
            if (_beforeSave == null) return;
            if (path == null)
            {
                foreach (var file in SaveDiskState(null))
                {
                    string before;
                    if (_beforeSave.TryGetValue(file.Key, out before) && before == file.Value) continue;
                    if (path != null) return;
                    path = file.Key;
                }
            }
            if (path == null) return;
            string stamp = SaveDiskStamp(path);
            string previous;
            if (stamp == null || (_beforeSave.TryGetValue(path, out previous) && previous == stamp)) return;
        }

        string key = PersistentCareerKey(path);
        if (key == null)
        {
            // 原生读档已经确认成功，但无法取得文件名时，该次会话有自己的基点和邮件目录。
            if (!load) return;
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 读档回执无可识别文件路径，本次会话独立。");
            key = "loaded-session-" + Guid.NewGuid().ToString("N");
        }
        lock (CareerLock)
        {
            _confirmedCareerKey = key;
            _confirmedCareerPath = path;
            _loadingCareer = false;
            _requestedLoadPath = null;
            _selectedLoadPath = null;
            _requestedSavePath = null;
            _beforeSave = null;
        }
        DynamicPaPlugin.Sink.LogInfo(load ? "DYNAMIC PA: 已确认原生读档，等待当前档基点。"
            : "DYNAMIC PA: 已确认首次保存文件落盘，等待当前档基点。");
    }

    static bool CareerCanRun()
    {
        return _scoutCareerPanel != IntPtr.Zero && !_creatingCareer && !_loadingCareer && _confirmedCareerKey != null;
    }

    static bool IsCareerEpoch(int epoch)
    {
        return Volatile.Read(ref _careerEpoch) == epoch && _confirmedCareerKey != null;
    }

    static bool PrepareConfirmedCareer()
    {
        if (!CareerCanRun()) return false;
        int epoch = Volatile.Read(ref _careerEpoch);
        if (_preparedEpoch == epoch) return true;
        if (Volatile.Read(ref _busy) != 0) return false;
        DateTime date;
        if (!TryReadDate(out date) || date.Year < 2000) return false;
        lock (CareerLock)
        {
            if (!IsCareerEpoch(epoch)) return false;
            string id;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                id = "saved-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(_confirmedCareerKey))).Replace("-", "");
            ResetBaseline();
            string folder = DynamicPaConfig.SnapshotDirectory.Value;
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(Paths.ConfigPath, "FM27DynamicPA-saves");
            Directory.CreateDirectory(folder);
            _snapshotPath = Path.Combine(folder, id + ".txt");
            LoadSnapshot();
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: 当前档基点 " + id + " 已有记录=" + _snapshots.Count);
            _saveId = id;
            _saveFileKey = _confirmedCareerKey;
            _pendingMailKey = "";
            _outboxThisSession = 0;
            _storiesThisSession = 0;
            _writesThisSession = 0;
            _lastOutboxLines = "";
            _nextPoll = 0;
            NameByUidCache.Clear();
            _preparedEpoch = epoch;
        }
        return true;
    }




    static IntPtr _scoutCareerPanel;
    static bool _scoutCareerVisible;
    static float _nextScoutCareerCheck;

    internal static void EnterScoutCareer(IntPtr panel)
    {
        if (_scoutCareerPanel == panel) return;
        CloseScoutCareerUi();
        _scoutCareerPanel = panel;
    }

    internal static void LeaveScoutCareer(IntPtr panel)
    {
        if (panel != IntPtr.Zero && panel != _scoutCareerPanel) return;
        _scoutCareerPanel = IntPtr.Zero;
        CloseScoutCareerUi();
        _nextScoutCareerCheck = 0f;
    }

    static void CloseScoutCareerUi()
    {
        _scoutCareerVisible = false;
        _scoutToggleQueued = false;
        _scoutHideQueued = false;
        if (_scoutPage != null) { try { _scoutPage.RemoveFromHierarchy(); } catch { } }
        _scoutPage = null;
        _scoutPageOpen = false;
        _scoutPageDirty = true;
        _pendingMailKey = "";
        _scoutBallMouseDown = false;
        RemoveScoutBall();
        ClearPaToasts();
        UpdateScoutOverlayPicking();
    }

    static bool HasLoadedScoutCareer()
    {
        if (!_saveReady || !CareerCanRun() || !DynamicPaConfig.ScoutTab.Value) return false;
        DateTime date;
        if (!TryReadDate(out date) || date.Year < 2000) return false;
        long module = ModuleBase();
        ulong begin = ReadU64(module + PlayerArrayPair);
        ulong end = ReadU64(module + PlayerArrayPair + 8);
        return begin != 0 && end > begin && (end - begin) % 8 == 0 && (end - begin) / 8 <= 200000;
    }

    static void UpdateScoutCareerUi()
    {
        if (_scoutCareerPanel == IntPtr.Zero) return;
        float now = Time.unscaledTime;
        if (now < _nextScoutCareerCheck) return;
        _nextScoutCareerCheck = now + 0.25f;
        if (HasLoadedScoutCareer()) _scoutCareerVisible = true;
        else if (_scoutCareerVisible) CloseScoutCareerUi();
    }

    [HideFromIl2Cpp]
    static void ScoutNavTick()
    {
        try
        {
            UpdateScoutCareerUi();
            // 后台头像扫描只在主线程贴图；窗口已关时请求会被直接丢弃。
            ProcessFaceJobs();
            if (!_scoutCareerVisible) return;
            bool foregroundF3 = PaWindowsHotkey.Read();
            if (foregroundF3 || HotkeyDown(KeyCode.F3, "F3")) QueueScoutHotkey(foregroundF3);
            if (_scoutPageOpen)
            {
                bool esc = HotkeyDown(KeyCode.Escape, "Escape");
                if (esc) _scoutHideQueued = true;
            }
            if (_scoutHideQueued) { _scoutHideQueued = false; HideScoutPage(); }
            if (_scoutToggleQueued)
            {
                _scoutToggleQueued = false;
                if (_scoutPageOpen) HideScoutPage();
                else ShowScoutPage();
            }
            if (!DynamicPaConfig.FloatBall.Value && _scoutBall != null) RemoveScoutBall();
            if (!_scoutPageOpen) ShowScoutLauncherBall();
            PollScoutBallPointer();
            UpdateScoutOverlayPicking();
        }
        catch (Exception ex)
        {
            if (_scoutFails++ < 5) DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 球探窗口异常（不影响引擎） " + ex.Message);
        }
    }

    static void QueueScoutHotkey(bool focusedWindow)
    {
        if (!_scoutCareerVisible || !DynamicPaConfig.ScoutTab.Value || (!focusedWindow && !Application.isFocused)) return;
        if (Time.unscaledTime - _lastScoutKey < .15f) return;
        _lastScoutKey = Time.unscaledTime;
        _scoutToggleQueued = true;
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: F3 已触发。");
    }

    // 快捷键：与游戏内 F6/F9 窗口完全一致，直接读 Input System（旧 Input 仅兜底）
    static bool HotkeyDown(KeyCode legacy, string keyName)
    {
        try
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                if (keyName == "F3" && kb.f3Key.wasPressedThisFrame) return true;
                if (keyName == "Escape" && kb.escapeKey.wasPressedThisFrame) return true;
            }
        }
        catch { }
        try { return Input.GetKeyDown(legacy); } catch { return false; }
    }

    // 真实 UI 根：优先复用 FM27PersonalLife（生活分页）同款已验证路径（internal，走反射）
    static System.Reflection.MethodInfo _miLifeRoot, _miLifePlace, _miLifeFindNav;
    static bool _lifeApiTried;
    static void ResolveLifeApi()
    {
        if (_lifeApiTried) return;
        _lifeApiTried = true;
        try
        {
            System.Reflection.Assembly asm = null;
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "FM27PersonalLife") { asm = a; break; }
            if (asm == null) return;
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            Type tp = asm.GetType("FM27PersonalLife.Fm27Panels");
            if (tp != null)
            {
                _miLifeRoot = tp.GetMethod("Root", F);
                _miLifePlace = tp.GetMethod("PlaceContentOverlay", F);
            }
            Type st = asm.GetType("FM27PersonalLife.SkinTabs");
            if (st != null) _miLifeFindNav = st.GetMethod("FindNavigationNodes", F);
        }
        catch { }
    }

    static VisualElement LifeRoot()
    {
        ResolveLifeApi();
        try { return _miLifeRoot != null ? _miLifeRoot.Invoke(null, null) as VisualElement : null; }
        catch { return null; }
    }

    static bool PlaceOverlay(VisualElement root, VisualElement overlay)
    {
        ResolveLifeApi();
        try { return _miLifePlace != null && (bool)_miLifePlace.Invoke(null, new object[] { root, overlay, true }); }
        catch { return false; }
    }


    static VisualElement ScoutRoot()
    {
        try
        {
            VisualElement r = LifeRoot();
            if (r != null) return r;
        }
        catch { }
        // 兜底：旧 FMNavigationManager 路径
        try
        {
            var arr = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<FM.UI.FMNavigationManager>());
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    FM.UI.FMNavigationManager mgr = arr[i].Cast<FM.UI.FMNavigationManager>();
                    if (mgr == null) continue;
                    UIDocument doc = mgr.NavigationUIDocument;
                    if (doc == null) continue;
                    VisualElement r = doc.rootVisualElement;
                    if (r != null) return r;
                }
            }
        }
        catch { }
        return null;
    }







    // 与游戏内 F6 设置窗口同款：自建 UIDocument + PanelSettings 覆盖层
    // sortingOrder 1000 / ScaleWithScreenSize 1680×1050 / 复用游戏 ThemeStyleSheet
    static VisualElement EnsureScoutOverlay()
    {
        try
        {
            if (_scoutDoc != null)
            {
                // UIDocument 在 27.2 会在下一帧替换 rootVisualElement；这里始终跟随活动根节点，
                // 且 panel 未挂载时返回 null 让调用方下一帧重试，避免每个 tick 新建 GameObject。
                VisualElement live = null;
                try { live = _scoutDoc.rootVisualElement; } catch { }
                if (live != null)
                {
                    if (!ReferenceEquals(live, _scoutOverlayRoot))
                    {
                        _scoutOverlayRoot = live;
                        // 27.2 会替换根节点；旧根上的球/页面都随旧树丢弃，这里同步清空引用以便重建。
                        _scoutBall = null;
                        _scoutBallFace = null;
                        _scoutBallExposure = null;
                        _scoutBallRing = null;
                        _scoutBallArtwork = null;
                        _scoutBallArtworkVisible = false;
                        _scoutPage = null;
                        _scoutPageOpen = false;
                        _scoutCollapsed = false;
                        _scoutOverlayRoot.name = "FM27DynamicPARoot";
                        _scoutOverlayRoot.pickingMode = PickingMode.Ignore;
                        _scoutOverlayRoot.style.width = Length.Percent(100f);
                        _scoutOverlayRoot.style.height = Length.Percent(100f);
                    }
                    if (_scoutOverlayRoot.panel != null) return _scoutOverlayRoot;
                }
                return null;
            }
        }
        catch { }
        try
        {
            _scoutHost = new GameObject("FM27DynamicPAOverlay");
            UnityEngine.Object.DontDestroyOnLoad(_scoutHost);
            _scoutPanelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _scoutPanelSettings.name = "FM27DynamicPAOverlaySettings";
            _scoutPanelSettings.sortingOrder = 1000f;
            _scoutPanelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _scoutPanelSettings.referenceResolution = new Vector2Int(1680, 1050);
            _scoutPanelSettings.clearColor = false;
            try
            {
                var themes = Resources.FindObjectsOfTypeAll<ThemeStyleSheet>();
                if (themes != null && themes.Length > 0) _scoutPanelSettings.themeStyleSheet = themes[0];
            }
            catch { }
            _scoutDoc = _scoutHost.AddComponent<UIDocument>();
            _scoutDoc.panelSettings = _scoutPanelSettings;
            _scoutDoc.sortingOrder = 1000f;
            _scoutOverlayRoot = _scoutDoc.rootVisualElement;
            _scoutOverlayRoot.name = "FM27DynamicPARoot";
            _scoutOverlayRoot.pickingMode = PickingMode.Ignore;
            _scoutOverlayRoot.style.width = Length.Percent(100f);
            _scoutOverlayRoot.style.height = Length.Percent(100f);
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: F3 覆盖层已建立（sortingOrder 1000）。");
            return _scoutOverlayRoot;
        }
        catch (Exception ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 覆盖层创建失败 " + ex.Message);
            return null;
        }
    }

    static void ShowScoutPage()
    {
        if (!_scoutCareerVisible || !HasLoadedScoutCareer()) return;
        VisualElement host = EnsureScoutOverlay();
        if (host == null) { DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 无法打开球探窗口（覆盖层不可用）。"); return; }
        // 页面打开期间覆盖层需要可拾取，否则按钮/搜索框/下拉全部点不到。
        try { if (_scoutOverlayRoot != null) _scoutOverlayRoot.pickingMode = PickingMode.Position; } catch { }
        RemoveScoutBall();
        // F3 关闭时只把页面移出可视树，不销毁；没有新邮件时再次打开直接复用，避免重复构建造成卡顿。
        if (_scoutPage != null && !_scoutPageDirty)
        {
            try { host.Add(_scoutPage); } catch { }
            _scoutPageOpen = true;
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 球探窗口已打开（缓存页面）。");
            return;
        }
        if (_scoutPage != null)
        {
            try { _scoutPage.RemoveFromHierarchy(); } catch { }
            _scoutPage = null;
        }
        DateTime t0 = DateTime.UtcNow;
        _scoutPage = BuildScoutPage();
        _scoutPageDirty = false;
        try { host.Add(_scoutPage); } catch { }
        _scoutPageOpen = true;
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 球探窗口已打开（F3/Esc 关闭，构建 "
            + ((DateTime.UtcNow - t0).TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)) + "ms）。");
    }

    static void HideScoutPage()
    {
        if (_scoutPage != null) { try { _scoutPage.RemoveFromHierarchy(); } catch { } }
        _scoutPageOpen = false;
        ShowScoutLauncherBall();
    }

    static void PublishPaToastBatch(List<PaToast> notices)
    {
        if (notices.Count == 0) return;
        lock (_paToastGate)
        {
            foreach (PaToast notice in notices)
            {
                if (notice.ClubUid == 0 || notice.ClubUid != _managedClubUid) continue;
                _paToastPendingCount++;
                if (notice.To > notice.From) _paToastPendingUp = true;
                else _paToastPendingDown = true;
                PaToast current = _paToastPending;
                if (current == null
                    || (notice.Story != current.Story ? notice.Story
                        : Math.Abs(notice.To - notice.From) > Math.Abs(current.To - current.From)))
                    _paToastPending = notice;
            }
        }
    }

    static PaToast TakePendingPaToast()
    {
        lock (_paToastGate)
        {
            PaToast next = _paToastPending;
            if (next != null)
            {
                next.BatchCount = _paToastPendingCount;
                next.MixedDirections = _paToastPendingUp && _paToastPendingDown;
            }
            _paToastPending = null;
            _paToastPendingCount = 0;
            _paToastPendingUp = _paToastPendingDown = false;
            return next;
        }
    }

    static void ClearPaToasts()
    {
        TakePendingPaToast();
        RemovePaToast();
    }

    static void RemovePaToast()
    {
        try { if (_paToastCard != null) _paToastCard.RemoveFromHierarchy(); } catch { }
        _paToastCard = null;
        _paToastCurrent = null;
        _paToastHover = _paToastFocus = false;
    }

    static bool PaToastsCanShow()
    {
        return _scoutCareerVisible && DynamicPaConfig.Enabled.Value && DynamicPaConfig.MailOutbox.Value
            && DynamicPaConfig.FloatBall.Value && !_scoutPageOpen
            && ActiveSaveBarrier.State == PaSaveBarrier.Phase.Open;
    }

    static bool PaToastUsesMotion(PaToast toast) => PaToastMotion.UsesMotion(toast.Preview, DynamicPaConfig.FloatingPaMotion.Value);

    static void PaToastTick()
    {
        try
        {
            if (!PaToastsCanShow())
            {
                if (_paToastCurrent != null || Volatile.Read(ref _paToastPending) != null) ClearPaToasts();
                return;
            }
            if (_paToastCurrent != null && !_paToastCurrent.Preview && _paToastCurrent.ClubUid != _managedClubUid)
                RemovePaToast();
            if (_paToastCurrent != null)
            {
                float now = Time.unscaledTime;
                float elapsed = now - _paToastBorn;
                if (now - _paToastFrameAt < 1f / 30f) return;
                float dt = now - _paToastFrameAt;
                _paToastFrameAt = now;
                bool up = _paToastCurrent.To > _paToastCurrent.From;
                bool story = _paToastCurrent.Story;
                bool animated = PaToastUsesMotion(_paToastCurrent);
                if (animated && _paToastCard != null)
                {
                    PaToastMotion.Frame frame = PaToastMotion.At(elapsed, story, up);
                    _paToastCard.style.visibility = frame.Opacity > .03f ? Visibility.Visible : Visibility.Hidden;
                    _paToastCard.style.opacity = frame.Opacity;
                    float rootWidth = ScoutRootWidth();
                    float rootHeight = ScoutRootHeight();
                    float direction = _scoutBallX < rootWidth * .5f ? -1f : 1f;
                    float clearance = PaToastMotion.CardClearance(elapsed, story, up);
                    Rect layout = _paToastCard.layout;
                    float x = _scoutBall == null ? 0f : direction * (frame.X - clearance);
                    float y = frame.Y;
                    if (layout.width > 0f && layout.height > 0f)
                    {
                        x = Mathf.Clamp(x, Mathf.Min(0f, 6f - layout.xMin), Mathf.Max(0f, rootWidth - 6f - layout.xMax));
                        y = Mathf.Clamp(y, Mathf.Min(0f, 6f - layout.yMin), Mathf.Max(0f, rootHeight - 6f - layout.yMax));
                    }
                    _paToastCard.style.translate = new Translate(new Length(x), new Length(y), 0f);
                    _paToastCard.style.scale = new StyleScale(new Scale(new Vector2(frame.Scale, frame.Scale)));
                }
                float delay = animated ? PaToastMotion.RevealDelay(story, up) : 0f;
                if (_paToastCurrent.Preview && !_paToastCurrent.RevealLogged && elapsed >= delay + .12f)
                {
                    _paToastCurrent.RevealLogged = true;
                    DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 已揭示动效预览 " + _paToastCurrent.PreviewName);
                }
                if (elapsed >= delay && !_paToastHover && !_paToastFocus) _paToastRemaining -= dt;
                if (_paToastRemaining <= 0f) RemovePaToast();
                return;
            }
            if (_busy != 0) return;
            PaToast next = TakePendingPaToast();
            if (next != null && next.ClubUid != 0 && next.ClubUid == _managedClubUid) ShowPaToast(next);
        }
        catch (Exception ex)
        {
            RemovePaToast();
            if (_scoutFails++ < 5) DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 提示卡异常 " + ex.Message);
        }
    }

    static void ShowPaToast(PaToast t)
    {
        try
        {
            VisualElement host = EnsureScoutOverlay();
            if (host == null || t == null) return;

            RemovePaToast();
            _paToastCurrent = t;
            bool upward = t.To > t.From;
            Color accent = upward ? new Color(.75f, .88f, 1f, 1f) : new Color(.99f, .72f, .48f, 1f);

            VisualElement card = new VisualElement();
            card.pickingMode = PickingMode.Position;
            card.style.position = Position.Absolute;
            float rootWidth = ScoutRootWidth();
            float rootHeight = ScoutRootHeight();
            bool nextToBall = _scoutBall != null && rootWidth >= 440f;
            if (nextToBall)
            {
                if (_scoutBallX >= rootWidth * .5f) card.style.right = rootWidth - _scoutBallX + 17f;
                else card.style.left = _scoutBallX + ScoutBallSize + 17f;
                card.style.top = Mathf.Clamp(_scoutBallY - 38f, 12f, Mathf.Max(12f, rootHeight - 230f));
            }
            else
            {
                card.style.right = 24f;
                card.style.bottom = 24f;
            }
            card.style.width = Mathf.Min(394f, Mathf.Max(180f, nextToBall ? rootWidth * .5f - 82f : rootWidth - 48f));
            card.style.paddingLeft = 18f;
            card.style.paddingRight = 16f;
            card.style.paddingTop = 14f;
            card.style.paddingBottom = 13f;
            card.style.backgroundColor = new StyleColor(upward ? new Color(.055f, .088f, .145f, 1f) : new Color(.105f, .079f, .09f, 1f));
            card.style.borderLeftWidth = 4f;
            card.style.borderLeftColor = new StyleColor(accent);
            card.style.borderTopWidth = t.Story ? 2f : 1f;
            card.style.borderRightWidth = 1f;
            card.style.borderBottomWidth = 1f;
            card.style.borderTopColor = new StyleColor(t.Story
                ? new Color(.72f, .57f, .33f, .95f) : new Color(.28f, .36f, .49f, .90f));
            card.style.borderRightColor = new StyleColor(new Color(0.28f, 0.36f, 0.49f, 0.9f));
            card.style.borderBottomColor = new StyleColor(new Color(0.28f, 0.36f, 0.49f, 0.9f));
            card.style.borderTopLeftRadius = 7f;
            card.style.borderTopRightRadius = 7f;
            card.style.borderBottomLeftRadius = 7f;
            card.style.borderBottomRightRadius = 7f;

            VisualElement head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.alignItems = Align.Center;
            head.style.justifyContent = Justify.SpaceBetween;
            Label chip = LText(t.Story ? (upward ? "突破跟踪" : "回落跟踪") : t.Category, 10, true);
            chip.style.backgroundColor = new StyleColor(accent);
            chip.style.color = new StyleColor(new Color(0.04f, 0.06f, 0.08f, 1f));
            chip.style.paddingLeft = 6f;
            chip.style.paddingRight = 6f;
            chip.style.paddingTop = 2f;
            chip.style.paddingBottom = 2f;
            chip.style.borderTopLeftRadius = 3f;
            chip.style.borderTopRightRadius = 3f;
            chip.style.borderBottomLeftRadius = 3f;
            chip.style.borderBottomRightRadius = 3f;
            Label eyebrow = LText(t.Preview ? "动效预览 · 无存档变更" : t.BatchCount > 1
                ? "本队 " + t.BatchCount + " 封新报告" + (t.MixedDirections ? " · 有升有降" : "")
                : "任职俱乐部 · 球探报告", 9, false);
            eyebrow.style.color = new StyleColor(new Color(0.54f, 0.63f, 0.75f, 1f));
            head.Add(chip);
            head.Add(eyebrow);
            card.Add(head);

            Label title = LText(t.Title, 18, true);
            title.style.whiteSpace = WhiteSpace.Normal;
            title.style.color = new StyleColor(new Color(0.95f, 0.97f, 1f, 1f));
            title.style.marginTop = 6f;
            card.Add(title);

            Label meta = LText(t.Meta, 9, false);
            meta.style.whiteSpace = WhiteSpace.Normal;
            meta.style.color = new StyleColor(new Color(0.56f, 0.65f, 0.77f, 1f));
            meta.style.marginTop = 2f;
            card.Add(meta);

            VisualElement paRow = new VisualElement();
            paRow.style.flexDirection = FlexDirection.Row;
            paRow.style.alignItems = Align.Center;
            paRow.style.marginTop = 5f;
            string change = (upward ? "+" : "") + (t.To - t.From).ToString(CultureInfo.InvariantCulture);
            Label pa = LText(DynamicPaConfig.ShowExactReportPa.Value ? "PA " + t.From + " → " + t.To
                : (upward ? "↑ 上调 " : "↓ 下调 ") + change, 13, true);
            pa.style.color = new StyleColor(accent);
            paRow.Add(pa);
            Label tag = LText(t.Tag, 9, false);
            tag.style.color = new StyleColor(new Color(0.53f, 0.62f, 0.74f, 1f));
            tag.style.marginLeft = 9f;
            tag.style.whiteSpace = WhiteSpace.Normal;
            paRow.Add(tag);
            card.Add(paRow);

            Label body = LText(t.Body, 10, false);
            body.style.whiteSpace = WhiteSpace.Normal;
            body.style.color = new StyleColor(new Color(0.74f, 0.81f, 0.90f, 0.98f));
            body.style.marginTop = 5f;
            card.Add(body);

            VisualElement actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.justifyContent = Justify.FlexEnd;
            actions.style.alignItems = Align.Center;
            actions.style.marginTop = 8f;
            Button open = LBtn(t.Preview ? "收件箱" : "打开", delegate
            {
                string key = t.Key;
                RemovePaToast();
                _mailFilter = 0;
                _mailSearch = "";
                _mailClub = "";
                _pendingMailKey = key ?? "";
                _scoutPageDirty = true;
                try { ShowScoutPage(); } catch { }
            }, "ghost");
            open.style.width = 88f;
            open.style.height = 31f;
            open.style.whiteSpace = WhiteSpace.NoWrap;
            open.style.paddingLeft = 8f;
            open.style.paddingRight = 8f;
            open.style.backgroundColor = new StyleColor(accent);
            open.style.color = new StyleColor(new Color(0.04f, 0.06f, 0.08f, 1f));
            Button later = LBtn("稍后", delegate
            {
                RemovePaToast();
            }, "ghost");
            later.style.width = 68f;
            later.style.height = 31f;
            later.style.whiteSpace = WhiteSpace.NoWrap;
            later.style.marginLeft = 6f;
            actions.Add(open);
            actions.Add(later);
            card.Add(actions);

            card.RegisterCallback((EventCallback<PointerEnterEvent>)new Action<PointerEnterEvent>(_ => _paToastHover = true));
            card.RegisterCallback((EventCallback<PointerLeaveEvent>)new Action<PointerLeaveEvent>(_ => _paToastHover = false));
            card.RegisterCallback((EventCallback<FocusInEvent>)new Action<FocusInEvent>(_ => _paToastFocus = true));
            card.RegisterCallback((EventCallback<FocusOutEvent>)new Action<FocusOutEvent>(_ => _paToastFocus = false));
            if (PaToastUsesMotion(t)) card.style.visibility = Visibility.Hidden;
            _paToastBorn = _paToastFrameAt = Time.unscaledTime;
            _paToastRemaining = t.Preview ? 12f : t.Story ? 6.8f : 4.3f;
            host.Add(card);
            _paToastCard = card;
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 提示卡 " + t.Category + " " + t.Player + " PA " + t.From + "->" + t.To);
        }
        catch (Exception ex)
        {
            if (_scoutFails++ < 5) DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 提示卡构建失败 " + ex.Message);
        }
    }


    // ============ FM27PersonalLife.Ui 反射包装（游戏主题字体/样式，中文可正常渲染） ============
    static MethodInfo _uiText, _uiCaps, _uiBtn, _uiCard, _uiRow, _uiStyleScroll;
    static bool _uiTried;
    static void ResolveUi()
    {
        if (_uiTried) return;
        _uiTried = true;
        try
        {
            Assembly asm = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "FM27PersonalLife") { asm = a; break; }
            if (asm == null) return;
            Type ui = asm.GetType("FM27PersonalLife.Ui");
            if (ui == null) return;
            const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            foreach (MethodInfo m in ui.GetMethods(F))
            {
                int n = m.GetParameters().Length;
                if (m.Name == "Text" && n == 4) _uiText = m;
                else if (m.Name == "Caps" && n == 2) _uiCaps = m;
                else if (m.Name == "Btn" && n == 3) _uiBtn = m;
                else if (m.Name == "Card" && n == 5) _uiCard = m;
                else if (m.Name == "Row" && n == 0) _uiRow = m;
                else if (m.Name == "StyleScroll" && n == 1) _uiStyleScroll = m;
            }
        }
        catch (Exception ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: Ui 反射失败，回退默认字体（中文可能空白） " + ex.Message);
        }
    }

    static Label LText(string s, int size, bool bold)
    {
        ResolveUi();
        if (_uiText != null) { try { return (Label)_uiText.Invoke(null, new object[] { s, size, null, bold }); } catch { } }
        Label l = new Label(); l.text = s;
        ApplyCjkFont(l);
        return l;
    }

    static Label LCaps(string s)
    {
        ResolveUi();
        if (_uiCaps != null) { try { return (Label)_uiCaps.Invoke(null, new object[] { s, null }); } catch { } }
        Label l = new Label(); l.text = s;
        ApplyCjkFont(l);
        return l;
    }

    static Button LBtn(string s, Action a, string kind)
    {
        ResolveUi();
        if (_uiBtn != null) { try { return (Button)_uiBtn.Invoke(null, new object[] { s, a, (object)kind ?? "ghost" }); } catch { } }
        Button b = new Button(); b.text = s;
        ApplyCjkFont(b);
        try { b.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { a(); })); } catch { }
        return b;
    }

    static Font _cjkFont;
    static bool _cjkFontTried;

    // 没有 FM27PersonalLife 的 Ui 包装时，用系统 CJK 字体兜底，保证换电脑中文不空白。
    static Font CjkFont()
    {
        if (_cjkFontTried) return _cjkFont;
        _cjkFontTried = true;
        try
        {
            string[] installed = Font.GetOSInstalledFontNames();
            string[] prefer = new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "微软雅黑", "Noto Sans CJK SC", "Source Han Sans SC", "SimHei", "黑体", "SimSun", "宋体" };
            for (int i = 0; i < prefer.Length && _cjkFont == null; i++)
            {
                for (int k = 0; installed != null && k < installed.Length; k++)
                {
                    if (!string.Equals(installed[k], prefer[i], StringComparison.OrdinalIgnoreCase)) continue;
                    _cjkFont = Font.CreateDynamicFontFromOSFont(installed[k], 16);
                    break;
                }
            }
            if (_cjkFont == null && installed != null)
            {
                for (int k = 0; k < installed.Length; k++)
                {
                    string n = installed[k] ?? "";
                    if (n.IndexOf("YaHei", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("CJK", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Hei", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _cjkFont = Font.CreateDynamicFontFromOSFont(n, 16);
                        if (_cjkFont != null) break;
                    }
                }
            }
        }
        catch { }
        return _cjkFont;
    }

    static void ApplyCjkFont(VisualElement e)
    {
        if (e == null) return;
        Font f = CjkFont();
        if (f == null) return;
        try { e.style.unityFont = f; } catch { }
    }

    static VisualElement LCard(VisualElement parent, float basis)
    {
        ResolveUi();
        if (_uiCard != null) { try { return (VisualElement)_uiCard.Invoke(null, new object[] { parent, basis, null, null, 14 }); } catch { } }
        VisualElement c = new VisualElement();
        if (parent != null) parent.Add(c);
        return c;
    }

    static VisualElement LRow()
    {
        ResolveUi();
        if (_uiRow != null) { try { return (VisualElement)_uiRow.Invoke(null, null); } catch { } }
        return new VisualElement();
    }

    static void LStyleScroll(ScrollView v)
    {
        ResolveUi();
        if (_uiStyleScroll != null) { try { _uiStyleScroll.Invoke(null, new object[] { v }); return; } catch { } }
    }


    // 原生二级页签：纯文字 + 选中白色下划线（与游戏二级导航同款）
    static Label TextTab(string text, Action onClick)
    {
        Label t = LText(text, 14, false);
        t.style.marginRight = 5f;
        t.style.paddingTop = 5f;
        t.style.paddingBottom = 5f;
        t.style.paddingLeft = 8f;
        t.style.paddingRight = 8f;
        t.style.whiteSpace = WhiteSpace.NoWrap;
        t.style.flexShrink = 0f;
        try
        {
            if (onClick != null)
            {
                t.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { onClick(); }));
            }
        }
        catch { }
        return t;
    }

    static void PaintTextTab(Label t, bool active)
    {
        if (t == null) return;
        t.style.color = new StyleColor(active ? new Color(0.96f, 0.97f, 1f, 1f) : new Color(0.58f, 0.66f, 0.76f, 1f));
        t.style.backgroundColor = new StyleColor(active ? new Color(.095f, .40f, .52f, 1f) : new Color(.105f, .15f, .20f, 1f));
        t.style.borderBottomWidth = 1f;
        t.style.borderBottomColor = new StyleColor(active ? new Color(.48f, .80f, .91f, 1f) : new Color(.27f, .34f, .42f, 1f));
    }

    // 原生卡片容器（Ui.Card：游戏主题材质/圆角/留白），失败回退空白容器
    static VisualElement NewCard(VisualElement host, float bottom)
    {
        VisualElement card = LCard(host, 216f);
        if (card == null) { card = new VisualElement(); host.Add(card); }
        try { card.style.marginBottom = bottom; } catch { }
        return card;
    }

    static int _scoutSort;

    static string ScoutSortLabel(int mode)
    {
        if (mode == 0) return "上调·高→低";
        if (mode == 1) return "上调·低→高";
        if (mode == 2) return "下调·高→低";
        if (mode == 3) return "下调·低→高";
        return "日期 ↓";
    }

    static int ScoutDelta(string[] r) { return ParseP(r[7]) - ParseP(r[6]); }

    static void SortScoutRows(List<string[]> rows, int mode)
    {
        rows.Sort(delegate (string[] a, string[] b)
        {
            int da = ScoutDelta(a), db = ScoutDelta(b);
            if (mode == 0 || mode == 1)
            {
                bool ua = da > 0, ub = db > 0;
                if (ua != ub) return ua ? -1 : 1;
                if (ua)
                {
                    int pa = ParseP(a[7]), pb = ParseP(b[7]);
                    int d = mode == 0 ? pb.CompareTo(pa) : pa.CompareTo(pb);
                    if (d != 0) return d;
                }
            }
            else if (mode == 2 || mode == 3)
            {
                bool na = da < 0, nb = db < 0;
                if (na != nb) return na ? -1 : 1;
                if (na)
                {
                    int pa = ParseP(a[7]), pb = ParseP(b[7]);
                    int d = mode == 2 ? pb.CompareTo(pa) : pa.CompareTo(pb);
                    if (d != 0) return d;
                }
            }
            int t = string.CompareOrdinal(b[0], a[0]);
            if (t != 0) return t;
            t = string.CompareOrdinal(b[7], a[7]);
            if (t != 0) return t;
            return string.CompareOrdinal(a.Length > 10 ? a[10] : "", b.Length > 10 ? b[10] : "");
        });
    }

    static string NameInitials(string s)
    {
        if (string.IsNullOrEmpty(s)) return "评";
        if (HasCjk(s)) return s.Substring(0, 1);
        string[] parts = s.Split(' ');
        if (parts.Length >= 2 && parts[0].Length > 0 && parts[parts.Length - 1].Length > 0)
            return (parts[0].Substring(0, 1) + parts[parts.Length - 1].Substring(0, 1)).ToUpperInvariant();
        return s.Substring(0, 1).ToUpperInvariant();
    }

    // ================= 收件箱：头像 / 日期分组 / 邮件正文 =================
    static int _mailFilter; // 0 全部  1 上调  2 下调  3 未读
    static string _mailSearch = ""; // 球员名/俱乐部/联赛搜索词（回车或“搜索”后生效）
    static string _mailClub = "";   // ""=全部  __MY__=我的俱乐部  其他=精确俱乐部名
    static readonly HashSet<string> _readMailKeys = new HashSet<string>();
    static string _graphicsRoot;
    static List<string> _faceDirs;
    static Dictionary<string, string> _portraitIndex;
    static string _portraitRootSetting;
    static readonly Dictionary<string, string> _playerFaceCache = new Dictionary<string, string>();
    static Texture2D _playerFaceTex;
    static string _playerFacePath;
    static readonly object _faceGate = new object();
    static readonly ConcurrentQueue<FaceJob> _faceJobs = new ConcurrentQueue<FaceJob>();

    sealed class FaceJob
    {
        public VisualElement Box;
        public string Path;
        public byte[] Bytes;
    }
    static List<ScoutProfile> _scoutProfiles;

    internal sealed class ScoutProfile
    {
        internal string Name;
        internal string Title;
        internal string Region;
        internal string AvatarPath;
        internal Texture2D Tex;
        internal bool Tried;
    }

    static string GraphicsRootPath()
    {
        if (!string.IsNullOrEmpty(_graphicsRoot)) return _graphicsRoot;
        try
        {
            string custom = DynamicPaConfig.GraphicsRoot.Value;
            if (!string.IsNullOrEmpty(custom))
            {
                custom = Environment.ExpandEnvironmentVariables(custom.Trim().Trim('"'));
                if (Directory.Exists(custom))
                {
                    _graphicsRoot = custom;
                    return _graphicsRoot;
                }
            }
        }
        catch { }
        try
        {
            string doc = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(doc))
            {
                string p = Path.Combine(doc, "Sports Interactive", "Football Manager 27", "graphics");
                if (Directory.Exists(p))
                {
                    _graphicsRoot = p;
                    return _graphicsRoot;
                }
            }
        }
        catch { }
        try
        {
            // OneDrive 或自定义“文档”目录：从用户目录推导，绝不写死用户名。
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                string p = Path.Combine(home, "Documents", "Sports Interactive", "Football Manager 27", "graphics");
                if (Directory.Exists(p))
                {
                    _graphicsRoot = p;
                    return _graphicsRoot;
                }
            }
        }
        catch { }
        _graphicsRoot = "";
        return _graphicsRoot;
    }

    // 只索引目录、不枚举 50 万张图片；再按常见头像命名逐个目录直查，兼顾速度与任意子目录。
    static List<string> FaceDirs()
    {
        if (_faceDirs != null) return _faceDirs;
        _faceDirs = new List<string>();
        string root = GraphicsRootPath();
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return _faceDirs;
        try
        {
            Stack<string> stack = new Stack<string>();
            stack.Push(root);
            string[] skip = new string[] { "logos", "kits", "stadium_backgrounds", "FM27 Trophy Pack" };
            while (stack.Count > 0 && _faceDirs.Count < 3000)
            {
                string d = stack.Pop();
                _faceDirs.Add(d);
                string[] subs = null;
                try { subs = Directory.GetDirectories(d); } catch { }
                if (subs == null || subs.Length == 0) continue;
                Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
                for (int i = subs.Length - 1; i >= 0; i--)
                {
                    string leaf = Path.GetFileName(subs[i]);
                    bool blocked = false;
                    for (int k = 0; k < skip.Length; k++)
                        if (string.Equals(leaf, skip[k], StringComparison.OrdinalIgnoreCase)) { blocked = true; break; }
                    if (!blocked && (File.GetAttributes(subs[i]) & FileAttributes.ReparsePoint) == 0) stack.Push(subs[i]);
                }
            }
            _faceDirs.Sort(delegate (string a, string b)
            {
                int sa = FaceDirScore(a);
                int sb = FaceDirScore(b);
                if (sa != sb) return sb.CompareTo(sa);
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA FACE: graphics=" + root + " dirs=" + _faceDirs.Count);
        }
        catch { }
        return _faceDirs;
    }

    static int FaceDirScore(string dir)
    {
        string l = (dir ?? "").ToLowerInvariant();
        int s = 0;
        if (l.IndexOf("1. megapack", StringComparison.Ordinal) >= 0) s += 100;
        if (l.IndexOf("\\players", StringComparison.Ordinal) >= 0) s += 40;
        if (l.IndexOf("\\faces", StringComparison.Ordinal) >= 0) s += 30;
        if (l.IndexOf("face", StringComparison.Ordinal) >= 0) s += 10;
        s -= dir == null ? 0 : dir.Length / 30;
        return s;
    }

    static string FindPlayerFace(string uid)
    {
        try
        {
            if (!uint.TryParse(uid, NumberStyles.None, CultureInfo.InvariantCulture, out uint player) || player == 0) return null;
            lock (_faceGate)
            {
                string setting = DynamicPaConfig.GraphicsRoot.Value ?? "";
                if (!string.Equals(_portraitRootSetting, setting, StringComparison.Ordinal))
                {
                    _portraitRootSetting = setting;
                    _graphicsRoot = null;
                    _faceDirs = null;
                    _portraitIndex = null;
                    _playerFaceCache.Clear();
                }
                string cached;
                if (_playerFaceCache.TryGetValue(uid, out cached)) return string.IsNullOrEmpty(cached) ? null : cached;

                string root = GraphicsRootPath();
                List<string> dirs = FaceDirs();
                _portraitIndex ??= PaPortraitIndex.Build(root, dirs);
                string mapped = PaPortraitIndex.Resolve(_portraitIndex, uid);
                if (mapped != null)
                {
                    _playerFaceCache[uid] = mapped;
                    return mapped;
                }

                string u = player.ToString(CultureInfo.InvariantCulture);
                string u9 = u.PadLeft(9, '0');
                string[] stems = new string[]
                {
                    "face_" + u,
                    "face_" + u9,
                    u,
                    u9,
                    "face_" + u + "_01",
                    "face_" + u9 + "_01",
                    "face_" + u + "_1"
                };
                string[] exts = new string[] { ".png", ".jpg", ".jpeg" };
                for (int di = 0; di < dirs.Count; di++)
                {
                    string d = dirs[di];
                    for (int si = 0; si < stems.Length; si++)
                    {
                        for (int ei = 0; ei < exts.Length; ei++)
                        {
                            string p = Path.Combine(d, stems[si] + exts[ei]);
                            if (PaPortraitIndex.IsSafeFile(root, p))
                            {
                                _playerFaceCache[uid] = p;
                                return p;
                            }
                        }
                    }
                }
                _playerFaceCache[uid] = "";
            }
        }
        catch { }
        return null;
    }

    static void QueuePlayerFace(VisualElement box, string uid)
    {
        if (box == null || ParseU(uid) == 0 || ParseU(uid) >= 2002000000u) return;
        FaceJob job = new FaceJob { Box = box };
        Task.Run(delegate
        {
            try
            {
                job.Path = FindPlayerFace(uid);
                if (!string.IsNullOrEmpty(job.Path))
                {
                    job.Bytes = File.ReadAllBytes(job.Path);
                    _faceJobs.Enqueue(job);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        });
    }

    static void ProcessFaceJobs()
    {
        FaceJob job;
        int count = 0;
        while (count++ < 2 && _faceJobs.TryDequeue(out job))
        {
            try
            {
                if (job.Box.panel == null) continue;
                if (job.Path != _playerFacePath || _playerFaceTex == null)
                {
                    Texture2D next = DecodeFaceTexture(job.Bytes);
                    if (next == null) continue;
                    if (_playerFaceTex != null) UnityEngine.Object.Destroy(_playerFaceTex);
                    _playerFaceTex = next;
                    _playerFacePath = job.Path;
                }
                Image image = new Image();
                image.image = _playerFaceTex;
                image.scaleMode = ScaleMode.ScaleAndCrop;
                image.style.width = Length.Percent(100f);
                image.style.height = Length.Percent(100f);
                job.Box.Clear();
                job.Box.Add(image);
            }
            catch { }
        }
    }

    static Texture2D LoadTex(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return DecodeFaceTexture(File.ReadAllBytes(path));
        }
        catch { return null; }
    }

    static Texture2D DecodeFaceTexture(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        if (!tex.LoadImage(bytes))
        {
            UnityEngine.Object.Destroy(tex);
            return null;
        }
        tex.wrapMode = TextureWrapMode.Clamp;
        return tex;
    }

    static string ScoutDirPath()
    {
        List<string> cands = new List<string>();
        try
        {
            string asmDir = Path.GetDirectoryName(typeof(DynamicPaEngine).Assembly.Location);
            if (!string.IsNullOrEmpty(asmDir))
            {
                cands.Add(Path.Combine(asmDir, "scouts"));
                cands.Add(Path.Combine(asmDir, "FM27DynamicPA", "scouts"));
            }
        }
        catch { }
        try { cands.Add(Path.Combine(Paths.PluginPath, "FM27DynamicPA", "scouts")); } catch { }
        try { cands.Add(Path.Combine(Paths.PluginPath, "scouts")); } catch { }
        for (int i = 0; i < cands.Count; i++)
            if (Directory.Exists(cands[i])) return cands[i];
        return cands.Count > 0 ? cands[0] : "";
    }

    static List<ScoutProfile> ScoutProfiles()
    {
        if (_scoutProfiles != null) return _scoutProfiles;
        _scoutProfiles = new List<ScoutProfile>();
        string dir = ScoutDirPath();
        string[] fallback = new string[]
        {
            "沈岚|首席球探|东亚|shen_lan.jpg",
            "林知夏|区域球探|中国|lin_zhixia.jpg",
            "顾清禾|青年球探|欧洲|gu_qinghe.jpg",
            "唐若宁|技术球探|南美|tang_ruoning.jpg",
            "许蔓|门将球探|欧洲|xu_man.jpg",
            "苏念|数据球探|全球|su_nian.jpg"
        };
        try
        {
            string file = Path.Combine(dir, "scouts.txt");
            string[] lines = File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8) : fallback;
            for (int i = 0; i < lines.Length && _scoutProfiles.Count < 200; i++)
            {
                string line = (lines[i] ?? "").Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] a = line.Split('|');
                if (a.Length < 1 || string.IsNullOrEmpty(a[0].Trim())) continue;
                ScoutProfile p = new ScoutProfile();
                p.Name = a[0].Trim();
                p.Title = a.Length > 1 && a[1].Trim().Length > 0 ? a[1].Trim() : "球探";
                p.Region = a.Length > 2 ? a[2].Trim() : "";
                string av = a.Length > 3 ? a[3].Trim() : "";
                if (av.Length > 0 && !Path.IsPathRooted(av) && av.IndexOf("..", StringComparison.Ordinal) < 0)
                {
                    string ap = Path.Combine(dir, av);
                    if (File.Exists(ap)) p.AvatarPath = ap;
                }
                _scoutProfiles.Add(p);
            }
        }
        catch { }
        if (_scoutProfiles.Count == 0)
        {
            for (int i = 0; i < fallback.Length; i++)
            {
                string[] a = fallback[i].Split('|');
                ScoutProfile p = new ScoutProfile();
                p.Name = a[0]; p.Title = a[1]; p.Region = a[2];
                if (a.Length > 3) { string ap = Path.Combine(dir, a[3]); if (File.Exists(ap)) p.AvatarPath = ap; }
                _scoutProfiles.Add(p);
            }
        }
        try { DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA SCOUT: dir=" + dir + " profiles=" + _scoutProfiles.Count); } catch { }
        return _scoutProfiles;
    }

    static ScoutProfile ScoutFor(string[] r)
    {
        List<ScoutProfile> list = ScoutProfiles();
        if (list.Count == 0) return null;
        string key = (r != null && r.Length > 10 && r[10].Length > 0) ? r[10] : (r != null && r.Length > 1 ? r[1] : "scout");
        uint h = 2166136261u;
        for (int i = 0; i < key.Length; i++) { h ^= key[i]; h *= 16777619u; }
        return list[(int)(h % (uint)list.Count)];
    }

    static Texture2D ScoutAvatar(ScoutProfile p)
    {
        if (p == null) return null;
        if (p.Tex != null) return p.Tex;
        if (p.Tried) return null;
        p.Tried = true;
        p.Tex = LoadTex(p.AvatarPath);
        return p.Tex;
    }

    static string ScoutLabel(ScoutProfile p)
    {
        if (p == null) return "球探 · 潜力评估组";
        return p.Name + " · " + (string.IsNullOrEmpty(p.Title) ? "球探" : p.Title);
    }

    static VisualElement FaceBox(Texture2D tex, string fallback, float size)
    {
        VisualElement box = new VisualElement();
        box.style.width = size;
        box.style.height = size;
        box.style.flexShrink = 0f;
        box.style.backgroundColor = new StyleColor(new Color(0.12f, 0.18f, 0.27f, 1f));
        box.style.borderTopLeftRadius = 6f;
        box.style.borderTopRightRadius = 6f;
        box.style.borderBottomLeftRadius = 6f;
        box.style.borderBottomRightRadius = 6f;
        box.style.overflow = Overflow.Hidden;
        box.style.justifyContent = Justify.Center;
        box.style.alignItems = Align.Center;
        if (tex != null)
        {
            try
            {
                Image img = new Image();
                img.image = tex;
                img.scaleMode = ScaleMode.ScaleAndCrop;
                img.style.width = Length.Percent(100f);
                img.style.height = Length.Percent(100f);
                box.Add(img);
                return box;
            }
            catch { }
        }
        Label ini = LText(string.IsNullOrEmpty(fallback) ? "评" : fallback, (int)(size * 0.38f), true);
        ini.style.color = new StyleColor(new Color(0.86f, 0.92f, 1f, 1f));
        box.Add(ini);
        return box;
    }

    static string MailKey(string[] r)
    {
        if (r == null || r.Length < 2) return "";
        return r[0] + "|" + (r.Length > 10 ? r[10] : "") + "|" + r[1];
    }

    static string MailDateGroup(string date)
    {
        try
        {
            if (!string.IsNullOrEmpty(_lastMonth) && date.Length >= 7 && date.Substring(0, 7) == _lastMonth)
                return "本月";
            DateTime dt;
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return string.IsNullOrEmpty(date) ? "更早" : date;
            int diff = (DateTime.Now.Date - dt.Date).Days;
            if (diff <= 0) return "今天";
            if (diff == 1) return "昨天";
            if (diff < 7) return "星期" + "日一二三四五六"[(int)dt.DayOfWeek];
            return dt.ToString("yyyy年M月d日", CultureInfo.InvariantCulture);
        }
        catch { return date; }
    }

    static bool ContainsText(string s, string q)
    {
        return !string.IsNullOrEmpty(s) && !string.IsNullOrEmpty(q)
            && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static bool MailMatchesSearch(string[] r, string q)
    {
        if (string.IsNullOrEmpty(q)) return true;
        if (r == null || r.Length < 4) return false;
        return ContainsText(r[1], q) || ContainsText(r[2], q) || ContainsText(r[3], q);
    }

    static bool MailMatchesClub(string[] r, string filter)
    {
        if (string.IsNullOrEmpty(filter)) return true;
        if (r == null || r.Length < 3) return false;
        string club = r[2] ?? "";
        if (filter == "__MY__")
        {
            if (_managedClubUid == 0) return false;
            if (r.Length > 16 && uint.TryParse(r[16], NumberStyles.None, CultureInfo.InvariantCulture, out uint uid) && uid != 0)
                return uid == _managedClubUid;
            return !string.IsNullOrEmpty(_managedClubName) && string.Equals(club, _managedClubName, StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(club, filter, StringComparison.OrdinalIgnoreCase);
    }

    static string MailPreview(string[] r)
    {
        int from = ParseP(r[6]);
        int to = ParseP(r[7]);
        int d = to - from;
        string act = d > 0 ? "建议上调潜力" : (d < 0 ? "建议下调潜力" : "建议维持潜力");
        string club = string.IsNullOrEmpty(r[2]) ? "自由身" : r[2];
        return club + " · " + AgeText(r[4]) + " · " + act + " " + r[6] + "→" + r[7];
    }

    static string MailKindCode(string[] r)
    {
        return r != null && r.Length > 14 && !string.IsNullOrEmpty(r[14]) ? r[14] : "2";
    }

    static string MailKindText(string[] r)
    {
        string k = MailKindCode(r);
        if (k == "3") return "故事";
        if (k == "1") return "观察";
        return "确认";
    }

    static Color MailKindColor(string[] r)
    {
        string k = MailKindCode(r);
        if (k == "3") return new Color(0.90f, 0.72f, 0.32f, 1f);
        if (k == "1") return new Color(0.56f, 0.63f, 0.72f, 1f);
        return ParseP(r[7]) < ParseP(r[6])
            ? new Color(0.94f, 0.44f, 0.38f, 1f)
            : new Color(0.36f, 0.84f, 0.50f, 1f);
    }

    static Label KindBadge(string[] r)
    {
        string k = MailKindText(r);
        Color c = MailKindColor(r);
        Label b = LText(k, 8, true);
        b.style.color = new StyleColor(c);
        b.style.backgroundColor = new StyleColor(new Color(c.r, c.g, c.b, 0.16f));
        b.style.paddingLeft = 5f;
        b.style.paddingRight = 5f;
        b.style.paddingTop = 1f;
        b.style.paddingBottom = 1f;
        b.style.marginLeft = 5f;
        b.style.borderTopLeftRadius = 3f;
        b.style.borderTopRightRadius = 3f;
        b.style.borderBottomLeftRadius = 3f;
        b.style.borderBottomRightRadius = 3f;
        b.style.flexShrink = 0f;
        return b;
    }

    static void AddMailPara(VisualElement host, string text, float top)
    {
        Label p = LText(text, 13, false);
        p.style.whiteSpace = WhiteSpace.Normal;
        p.style.color = new StyleColor(new Color(0.84f, 0.89f, 0.95f, 1f));
        p.style.marginTop = top;
        host.Add(p);
    }

    static void AddKvRow(VisualElement host, string key, string val)
    {
        VisualElement row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.marginTop = 5f;
        Label k = LText(key, 11, false);
        k.style.width = 84f;
        k.style.color = new StyleColor(new Color(0.5f, 0.59f, 0.7f, 1f));
        row.Add(k);
        Label v = LText(val, 12, false);
        v.style.flexGrow = 1f;
        v.style.whiteSpace = WhiteSpace.Normal;
        v.style.color = new StyleColor(new Color(0.88f, 0.92f, 0.97f, 1f));
        row.Add(v);
        host.Add(row);
    }

    // ================= F3 主窗口：整页收件箱 =================
    static float ScoutRootWidth()
    {
        // PanelSettings 是 1680×1050 参考分辨率；worldBound 在 27.2 返回屏幕像素（2560×1600），
        // 但 left/top/style 使用的是 panel 逻辑坐标，直接用 worldBound 会把悬浮球推到屏幕外。
        try
        {
            if (_scoutOverlayRoot != null)
            {
                float w = _scoutOverlayRoot.layout.width;
                if (!float.IsNaN(w) && w > 1f) return w;
                w = _scoutOverlayRoot.resolvedStyle.width;
                if (!float.IsNaN(w) && w > 1f) return w;
            }
        }
        catch { }
        return 1680f;
    }

    static float ScoutRootHeight()
    {
        try
        {
            if (_scoutOverlayRoot != null)
            {
                float h = _scoutOverlayRoot.layout.height;
                if (!float.IsNaN(h) && h > 1f) return h;
                h = _scoutOverlayRoot.resolvedStyle.height;
                if (!float.IsNaN(h) && h > 1f) return h;
            }
        }
        catch { }
        return 1050f;
    }

    static void SaveScoutBounds(VisualElement page)
    {
        if (page == null || _scoutOverlayRoot == null) return;
        try
        {
            // layout 是 panel 逻辑坐标，与页面 left/top/width/height 同一套单位。
            Rect wb = page.layout;
            _scoutWinX = wb.x;
            _scoutWinY = wb.y;
            _scoutWinW = wb.width;
            _scoutWinH = wb.height;
            _scoutHasBounds = _scoutWinW > 100f && _scoutWinH > 100f;
        }
        catch { }
    }

    static void RemoveScoutBall()
    {
        _scoutBallHover = false;
        _scoutBallPressed = false;
        _scoutBallDragging = false;
        _scoutBallTilt = 0f;
        _scoutBallFace = null;
        _scoutBallExposure = null;
        _scoutBallRing = null;
        if (_scoutBallArtwork != null)
        {
            try { _scoutBallArtwork.RemoveFromHierarchy(); } catch { }
        }
        _scoutBallArtwork = null;
        _scoutBallArtworkVisible = false;
        _scoutBallMotionX = _scoutBallMotionY = 0f;
        _scoutBallSpin = default;
        _scoutBallBorn = 0f;
        _scoutBallLastClickAt = -100f;
        _scoutBallLastClickFrame = -1;
        _scoutBallPressOnBall = false;
        if (_scoutBall != null)
        {
            try { _scoutBall.RemoveFromHierarchy(); } catch { }
            _scoutBall = null;
        }
        _scoutCollapsed = false;
    }

    static void CollapseScoutToBall(VisualElement page)
    {
        if (page == null || _scoutOverlayRoot == null || _scoutCollapsed) return;
        SaveScoutBounds(page);
        try { page.RemoveFromHierarchy(); } catch { }
        _scoutPageOpen = false;
        _scoutCollapsed = true;
        RemoveScoutBall();
        _scoutCollapsed = true;

        float rootW = ScoutRootWidth(), rootH = ScoutRootHeight();
        float size = ScoutBallSize;
        float x = Mathf.Clamp(_scoutWinX + _scoutWinW * 0.5f - size * 0.5f, 10f, Mathf.Max(10f, rootW - size - 10f));
        float y = Mathf.Clamp(_scoutWinY + _scoutWinH * 0.5f - size * 0.5f, 10f, Mathf.Max(10f, rootH - size - 10f));
        ShowScoutBall(x, y, "窗口靠边，已收起为悬浮球");
    }

    static Texture2D _scoutBallTex;
    static Texture2D ScoutBallIcon()
    {
        if (_scoutBallTex != null) return _scoutBallTex;
        try
        {
            var cands = new List<string>();
            try
            {
                string asmDir = Path.GetDirectoryName(typeof(DynamicPaEngine).Assembly.Location);
                if (!string.IsNullOrEmpty(asmDir))
                {
                    cands.Add(Path.Combine(asmDir, "ball.png"));
                    cands.Add(Path.Combine(asmDir, "FM27DynamicPA", "ball.png"));
                }
            }
            catch { }
            try { cands.Add(Path.Combine(Paths.PluginPath, "FM27DynamicPA", "ball.png")); } catch { }
            try { cands.Add(Path.Combine(Paths.PluginPath, "ball.png")); } catch { }
            for (int i = 0; i < cands.Count; i++)
            {
                if (!File.Exists(cands[i])) continue;
                Texture2D t = LoadTex(cands[i]);
                if (t != null) { _scoutBallTex = t; return t; }
            }
        }
        catch { }
        return null;
    }

    static void AnimateScoutBall()
    {
        if (_scoutBall == null || _scoutBallRing == null) return;
        float now = Time.unscaledTime;
        bool motionAllowed = _paToastCurrent != null && PaToastUsesMotion(_paToastCurrent);
        bool spinning = motionAllowed && !_scoutBallDragging && now - _paToastBorn
            < PaToastMotion.Duration(_paToastCurrent.Story, _paToastCurrent.To > _paToastCurrent.From);
        if (!spinning && now < _nextScoutBallAnimation) return;
        _nextScoutBallAnimation = spinning ? 0f : now + 1f / 30f;
        float pulse = PaToastMotion.Breath(now - _scoutBallBorn);
        float s = 1f + 0.022f * pulse;
        if (_scoutBallHover) s += 0.075f;
        if (_scoutBallPressed) s -= 0.055f;
        if (_scoutBallDragging) s = 1.035f;
        PaToastMotion.Frame motion = default;
        var spin = new PaToastMotion.Spin(0f, 0f, 1f, 1f);
        bool positive = true;
        bool activeArtwork = false;
        if (spinning)
        {
            positive = _paToastCurrent.To > _paToastCurrent.From;
            float elapsed = now - _paToastBorn;
            motion = PaToastMotion.At(elapsed, _paToastCurrent.Story, positive);
            activeArtwork = true;
            spin = PaToastMotion.SpinAt(elapsed, _paToastCurrent.Story, positive);
        }
        _scoutBallSpin = spin;
        if (_scoutBallArtwork != null && (activeArtwork || _scoutBallArtworkVisible))
            _scoutBallArtwork.MarkDirtyRepaint();
        _scoutBallArtworkVisible = activeArtwork;
        float rootWidth = ScoutRootWidth();
        float rootHeight = ScoutRootHeight();
        float toward = _scoutBallX >= rootWidth * .5f ? -1f : 1f;
        if (!_scoutBallPressOnBall || _scoutBallDragging)
        {
            _scoutBallMotionX = toward * motion.BallX;
            _scoutBallMotionY = Mathf.Clamp(motion.BallY, Mathf.Min(0f, 8f - _scoutBallY),
                Mathf.Max(0f, rootHeight - _scoutBallY - ScoutBallSize - 8f));
        }
        _scoutBall.style.translate = new Translate(new Length(_scoutBallMotionX), new Length(_scoutBallMotionY), 0f);
        _scoutBall.style.scale = new StyleScale(new Scale(new Vector2(s, s)));
        if (_scoutBallFace != null)
        {
            float faceScale = (s + motion.BallScale) / s;
            var scale = new StyleScale(new Scale(new Vector2(faceScale * spin.Width, faceScale * spin.Height)));
            float angle = _scoutBallTilt + toward * motion.BallTilt + spin.Angle;
            Color tint = positive ? new Color(.91f, .97f, 1f) : new Color(.75f, .70f, .67f);
            var faceTint = new StyleColor(Color.Lerp(Color.white, tint, motion.Ring));
            _scoutBallFace.style.scale = scale;
            _scoutBallFace.style.rotate = new Rotate(angle);
            _scoutBallFace.style.unityBackgroundImageTintColor = faceTint;
            _scoutBallFace.style.opacity = spin.FaceOpacity;
            for (int i = 0; i < _scoutBallExposure.Length; i++)
            {
                VisualElement sample = _scoutBallExposure[i];
                sample.style.opacity = spin.ExposureOpacity(i);
                if (spin.Blur <= 0f) continue;
                sample.style.rotate = new Rotate(angle + spin.ExposureAngle(i));
                sample.style.scale = scale;
                sample.style.unityBackgroundImageTintColor = faceTint;
            }
        }
        float ringScale = PaToastMotion.HaloScale(pulse, _scoutBallHover);
        _scoutBallRing.style.scale = new StyleScale(new Scale(new Vector2(ringScale, ringScale)));
        _scoutBallRing.style.opacity = PaToastMotion.HaloOpacity(pulse, _scoutBallHover);
    }

    static VisualElement ScoutBallImage(Texture2D icon, float size)
    {
        var image = new VisualElement();
        image.pickingMode = PickingMode.Ignore;
        image.style.position = Position.Absolute;
        image.style.left = 0f;
        image.style.top = 0f;
        image.style.width = size;
        image.style.height = size;
        image.style.overflow = Overflow.Visible;
        image.style.backgroundImage = new StyleBackground(icon);
        return image;
    }

    static void ShowScoutBall(float x, float y, string log)
    {
        if (_scoutOverlayRoot == null) return;
        RemoveScoutBall();
        _scoutCollapsed = true;
        float size = ScoutBallSize;
        Button ball = new Button();
        ball.text = "";
        ball.focusable = false;
        ApplyCjkFont(ball);
        ball.style.position = Position.Absolute;
        ball.style.left = x;
        ball.style.top = y;
        _scoutBallX = x;
        _scoutBallY = y;
        ball.style.width = size;
        ball.style.height = size;
        ball.style.borderTopLeftRadius = size * 0.5f;
        ball.style.borderTopRightRadius = size * 0.5f;
        ball.style.borderBottomLeftRadius = size * 0.5f;
        ball.style.borderBottomRightRadius = size * 0.5f;
        Texture2D icon = ScoutBallIcon();
        VisualElement face = null;
        if (icon != null)
        {
            _scoutBallExposure = new VisualElement[PaToastMotion.ExposureSamples];
            for (int i = 0; i < _scoutBallExposure.Length; i++)
            {
                VisualElement sample = ScoutBallImage(icon, size);
                sample.style.opacity = 0f;
                _scoutBallExposure[i] = sample;
                ball.Add(sample);
            }
            face = ScoutBallImage(icon, size);
            ball.Add(face);
            ball.style.backgroundColor = new StyleColor(new Color(0f, 0f, 0f, 0f));
            ball.style.borderTopWidth = 0f;
            ball.style.borderBottomWidth = 0f;
            ball.style.borderLeftWidth = 0f;
            ball.style.borderRightWidth = 0f;
        }
        else
        {
            ball.text = "PA";
            ball.style.backgroundColor = new StyleColor(new Color(0.13f, 0.52f, 0.82f, 0.97f));
            ball.style.color = new StyleColor(Color.white);
            ball.style.fontSize = 14f;
            ball.style.borderTopWidth = 1f;
            ball.style.borderBottomWidth = 1f;
            ball.style.borderLeftWidth = 1f;
            ball.style.borderRightWidth = 1f;
            ball.style.borderTopColor = new StyleColor(new Color(0.55f, 0.82f, 1f, 0.9f));
            ball.style.borderBottomColor = new StyleColor(new Color(0.55f, 0.82f, 1f, 0.9f));
            ball.style.borderLeftColor = new StyleColor(new Color(0.55f, 0.82f, 1f, 0.9f));
            ball.style.borderRightColor = new StyleColor(new Color(0.55f, 0.82f, 1f, 0.9f));
        }
        ball.tooltip = "拖动可移动；双击打开球探收件箱（F3 也可）";
        ball.style.overflow = Overflow.Visible;

        // 细金环：呼吸时轻微扩散，拖动时放大，作为悬浮球的“雷达”动态。
        VisualElement ring = new VisualElement();
        ring.pickingMode = PickingMode.Ignore;
        ring.style.position = Position.Absolute;
        ring.style.left = -4f;
        ring.style.top = -4f;
        ring.style.width = size + 8f;
        ring.style.height = size + 8f;
        ring.style.borderTopLeftRadius = (size + 8f) * 0.5f;
        ring.style.borderTopRightRadius = (size + 8f) * 0.5f;
        ring.style.borderBottomLeftRadius = (size + 8f) * 0.5f;
        ring.style.borderBottomRightRadius = (size + 8f) * 0.5f;
        ring.style.borderTopWidth = 1.2f;
        ring.style.borderBottomWidth = 1.2f;
        ring.style.borderLeftWidth = 1.2f;
        ring.style.borderRightWidth = 1.2f;
        Color ringColor = new Color(0.95f, 0.73f, 0.30f, 0.55f);
        ring.style.borderTopColor = new StyleColor(ringColor);
        ring.style.borderBottomColor = new StyleColor(ringColor);
        ring.style.borderLeftColor = new StyleColor(ringColor);
        ring.style.borderRightColor = new StyleColor(ringColor);
        ring.style.backgroundColor = new StyleColor(new Color(0.95f, 0.73f, 0.30f, 0.025f));
        ring.style.opacity = 0.25f;
        ball.Add(ring);

        try
        {
            var artwork = new VisualElement();
            artwork.pickingMode = PickingMode.Ignore;
            artwork.style.position = Position.Absolute;
            artwork.style.left = -PaToastArtwork.Gutter;
            artwork.style.top = -PaToastArtwork.Gutter;
            artwork.style.width = size + 2f * PaToastArtwork.Gutter;
            artwork.style.height = size + 2f * PaToastArtwork.Gutter;
            artwork.generateVisualContent = (Il2CppSystem.Action<MeshGenerationContext>)new Action<MeshGenerationContext>(context =>
            {
                PaToast active = _paToastCurrent;
                if (active == null || _scoutBallDragging || !PaToastUsesMotion(active)) return;
                bool up = active.To > active.From;
                try { PaToastArtwork.Draw(context, size * .5f + PaToastArtwork.Gutter, size * .5f,
                    Time.unscaledTime - _paToastBorn, active.Story, up, _scoutBallX >= ScoutRootWidth() * .5f, _scoutBallSpin); }
                catch (Exception ex)
                {
                    if (_scoutFails++ < 5) DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 悬浮球轨迹绘制失败：" + ex.Message);
                }
            });
            (face ?? ball).Add(artwork);
            _scoutBallArtwork = artwork;
        }
        catch (Exception ex)
        {
            if (_scoutFails++ < 5) DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 悬浮球轨迹挂载失败：" + ex.Message);
        }

        _scoutOverlayRoot.Add(ball);
        _scoutBall = ball;
        _scoutBallFace = face;
        _scoutBallRing = ring;
        _scoutBallBorn = Time.unscaledTime;
        _nextScoutBallAnimation = 0f;
        _scoutBallMouseDown = ScoutMouseDown();
        try
        {
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: " + log + "。ball=" + x.ToString("0") + "," + y.ToString("0")
                + " root=" + ScoutRootWidth().ToString("0") + "x" + ScoutRootHeight().ToString("0")
                + " layout=" + _scoutOverlayRoot.layout.width.ToString("0") + "x" + _scoutOverlayRoot.layout.height.ToString("0")
                + " panel=" + (_scoutOverlayRoot.panel != null));
        }
        catch { }
    }

    static DateTime _nextLauncherBallTry = DateTime.MinValue;
    static void ShowScoutLauncherBall()
    {
        if (!_scoutCareerVisible || !DynamicPaConfig.FloatBall.Value || _scoutBall != null || _scoutPageOpen) return;
        if (DateTime.UtcNow < _nextLauncherBallTry) return;
        _nextLauncherBallTry = DateTime.UtcNow.AddSeconds(2);
        if (!HasLoadedScoutCareer()) return;
        if (EnsureScoutOverlay() == null) return;
        float rootW = ScoutRootWidth(), rootH = ScoutRootHeight();
        float size = ScoutBallSize;
        float x = Mathf.Clamp(rootW - size - ScoutBallEdgeInset, 10f, Mathf.Max(10f, rootW - size - 10f));
        float y = Mathf.Clamp(rootH * 0.62f, 70f, Mathf.Max(70f, rootH - size - 18f));
        if (_scoutLauncherPosition.HasValue)
        {
            Vector2 saved = _scoutLauncherPosition.Value;
            x = Mathf.Clamp(saved.x, 4f, Mathf.Max(4f, rootW - size - 4f));
            y = Mathf.Clamp(saved.y, 4f, Mathf.Max(4f, rootH - size - 4f));
        }
        ShowScoutBall(x, y, "默认悬浮球已显示（双击或 F3 打开）");
    }

    static void UpdateScoutOverlayPicking()
    {
        if (_scoutOverlayRoot == null) return;
        PickingMode mode = _scoutPageOpen || _scoutBallHover || _scoutBallPressOnBall
            ? PickingMode.Position : PickingMode.Ignore;
        if (_scoutOverlayRoot.pickingMode != mode) _scoutOverlayRoot.pickingMode = mode;
    }

    // 27.2 使用新 Input System，旧 Input.mousePosition / GetMouseButton 会直接失效。
    static Vector2 ScoutMousePosition()
    {
        try
        {
            var m = UnityEngine.InputSystem.Mouse.current;
            if (m != null) return m.position.ReadValue();
        }
        catch { }
        try { return Input.mousePosition; } catch { return Vector2.zero; }
    }

    static bool ScoutMouseDown()
    {
        try
        {
            var m = UnityEngine.InputSystem.Mouse.current;
            if (m != null) return m.leftButton.isPressed;
        }
        catch { }
        try { return Input.GetMouseButton(0); } catch { return false; }
    }

    // 双击打开：单击只记录时间，0.45 秒内第二次单击才打开；拖动不计数。
    // UITK 的 PointerUp 与原生轮询可能在同一帧各报一次，用帧号去重。
    static void RegisterScoutBallClick()
    {
        int frame = Time.frameCount;
        if (frame == _scoutBallLastClickFrame) return;
        float now = Time.unscaledTime;
        if (now - _scoutBallLastClickAt <= 0.45f)
        {
            _scoutBallLastClickFrame = frame;
            _scoutBallLastClickAt = -100f;
            RemoveScoutBall();
            ShowScoutPage();
            return;
        }
        _scoutBallLastClickFrame = frame;
        _scoutBallLastClickAt = now;
    }

    static bool _scoutBallMouseDown;
    static bool _scoutBallPressOnBall;
    static Vector2 _scoutBallDownPos;
    static Vector2 _scoutBallStartPos;
    static Vector2? _scoutLauncherPosition;
    static float _nextScoutBallAnimation;

    static void PollScoutBallPointer()
    {
        if (_scoutBall == null || _scoutPageOpen) return;
        bool down = ScoutMouseDown();
        Vector2 mouse = ScoutMousePosition();
        float width = ScoutRootWidth();
        float height = ScoutRootHeight();
        Vector2 point = new Vector2(
            mouse.x * width / Mathf.Max(1, Screen.width),
            (Screen.height - mouse.y) * height / Mathf.Max(1, Screen.height));
        float visualX = _scoutBallX + _scoutBallMotionX;
        float visualY = _scoutBallY + _scoutBallMotionY;
        bool over = point.x >= visualX - 4f && point.x <= visualX + ScoutBallSize + 4f
            && point.y >= visualY - 4f && point.y <= visualY + ScoutBallSize + 4f;
        _scoutBallHover = over;

        if (down && !_scoutBallMouseDown && over)
        {
            _scoutBallPressOnBall = true;
            _scoutBallPressed = true;
            _scoutBallDownPos = point;
            _scoutBallStartPos = new Vector2(visualX, visualY);
        }

        if (_scoutBallPressOnBall && down)
        {
            Vector2 delta = point - _scoutBallDownPos;
            if (_scoutBallDragging || delta.sqrMagnitude >= 16f)
            {
                _scoutBallDragging = true;
                _scoutBallX = Mathf.Clamp(_scoutBallStartPos.x + delta.x, 4f, Mathf.Max(4f, width - ScoutBallSize - 4f));
                _scoutBallY = Mathf.Clamp(_scoutBallStartPos.y + delta.y, 4f, Mathf.Max(4f, height - ScoutBallSize - 4f));
                _scoutBall.style.left = _scoutBallX;
                _scoutBall.style.top = _scoutBallY;
                _scoutLauncherPosition = new Vector2(_scoutBallX, _scoutBallY);
            }
        }

        bool click = !down && _scoutBallMouseDown && _scoutBallPressOnBall && !_scoutBallDragging && over;
        _scoutBallMouseDown = down;
        if (!down)
        {
            _scoutBallPressOnBall = false;
            _scoutBallPressed = false;
            _scoutBallDragging = false;
        }
        if (click) RegisterScoutBallClick();
    }

    static void MaybeCollapseScout(VisualElement page)
    {
        if (!DynamicPaConfig.FloatBall.Value || page == null || _scoutCollapsed) return;
        SaveScoutBounds(page);
        float rootW = ScoutRootWidth(), rootH = ScoutRootHeight();
        float edge = 24f;
        bool near = _scoutWinX <= edge || _scoutWinY <= edge
            || _scoutWinX + _scoutWinW >= rootW - edge
            || _scoutWinY + _scoutWinH >= rootH - edge;
        if (near) CollapseScoutToBall(page);
    }

    static void CloseScoutPageFromButton()
    {
        RemoveScoutBall();
        if (_scoutPage != null)
        {
            SaveScoutBounds(_scoutPage);
            try { _scoutPage.RemoveFromHierarchy(); } catch { }
            if (DynamicPaConfig.CloseForSession.Value)
            {
                _scoutPage = null;
                _scoutPageDirty = true;
            }
        }
        _scoutPageOpen = false;
        ShowScoutLauncherBall();
        DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 关闭按钮已关闭收件箱"
            + (DynamicPaConfig.CloseForSession.Value ? "（本次游戏销毁，F3 可重开）。" : "（仅隐藏，F3 可重开）。"));
    }

    // 原版收件箱的工具栏图标：放大镜 / 漏斗，纯 UITK 形状，不依赖字体里有没有符号。
    static VisualElement ToolIcon(bool search)
    {
        VisualElement root = new VisualElement();
        root.name = "tool-icon";
        root.pickingMode = PickingMode.Ignore;
        root.style.width = 15f;
        root.style.height = 15f;
        root.style.flexShrink = 0f;
        if (search)
        {
            VisualElement ring = new VisualElement();
            ring.name = "icon-ring";
            ring.pickingMode = PickingMode.Ignore;
            ring.style.position = Position.Absolute;
            ring.style.left = 1f;
            ring.style.top = 1f;
            ring.style.width = 9f;
            ring.style.height = 9f;
            ring.style.borderTopWidth = 1.5f;
            ring.style.borderBottomWidth = 1.5f;
            ring.style.borderLeftWidth = 1.5f;
            ring.style.borderRightWidth = 1.5f;
            ring.style.borderTopLeftRadius = 5f;
            ring.style.borderTopRightRadius = 5f;
            ring.style.borderBottomLeftRadius = 5f;
            ring.style.borderBottomRightRadius = 5f;
            root.Add(ring);
            VisualElement handle = new VisualElement();
            handle.name = "icon-handle";
            handle.pickingMode = PickingMode.Ignore;
            handle.style.position = Position.Absolute;
            handle.style.left = 8.5f;
            handle.style.top = 10f;
            handle.style.width = 6f;
            handle.style.height = 1.5f;
            handle.style.rotate = new Rotate(45f);
            root.Add(handle);
        }
        else
        {
            float[] tops = new float[] { 2f, 6.5f, 11f };
            float[] widths = new float[] { 13f, 9f, 5f };
            for (int i = 0; i < tops.Length; i++)
            {
                VisualElement bar = new VisualElement();
                bar.name = "icon-bar";
                bar.pickingMode = PickingMode.Ignore;
                bar.style.position = Position.Absolute;
                bar.style.left = 1f;
                bar.style.top = tops[i];
                bar.style.width = widths[i];
                bar.style.height = 1.5f;
                root.Add(bar);
            }
        }
        return root;
    }

    static void WalkVisual(VisualElement root, Action<VisualElement> f)
    {
        if (root == null) return;
        f(root);
        int n = root.childCount;
        for (int i = 0; i < n; i++) WalkVisual(root[i], f);
    }

    static void TintToolIcon(Button button, Color color)
    {
        if (button == null) return;
        WalkVisual(button, delegate (VisualElement e)
        {
            if (e.name == "icon-ring")
            {
                e.style.borderTopColor = new StyleColor(color);
                e.style.borderBottomColor = new StyleColor(color);
                e.style.borderLeftColor = new StyleColor(color);
                e.style.borderRightColor = new StyleColor(color);
            }
            else if (e.name == "icon-handle" || e.name == "icon-bar")
            {
                e.style.backgroundColor = new StyleColor(color);
            }
        });
    }

    static void StylePopupField(DropdownField drop)
    {
        if (drop == null) return;
        drop.style.height = 26f;
        drop.style.minHeight = 26f;
        drop.style.maxHeight = 26f;
        drop.style.fontSize = 10f;
        drop.style.marginTop = 0f;
        drop.style.marginBottom = 0f;
        WalkVisual(drop, delegate (VisualElement e)
        {
            if (e.ClassListContains("unity-base-popup-field__input"))
            {
                e.style.height = Length.Percent(100f);
                e.style.minHeight = 26f;
                e.style.paddingLeft = 7f;
                e.style.paddingRight = 22f;
                e.style.paddingTop = 0f;
                e.style.paddingBottom = 0f;
                e.style.marginTop = 0f;
                e.style.marginBottom = 0f;
                e.style.flexGrow = 1f;
                e.style.alignItems = Align.Center;
                e.style.justifyContent = Justify.FlexStart;
            }
            else if (e.ClassListContains("unity-base-popup-field__text") || e is TextElement)
            {
                e.style.height = Length.Percent(100f);
                e.style.minHeight = 22f;
                e.style.paddingTop = 0f;
                e.style.paddingBottom = 0f;
                e.style.marginTop = 0f;
                e.style.marginBottom = 0f;
                e.style.unityTextAlign = TextAnchor.MiddleLeft;
                e.style.whiteSpace = WhiteSpace.NoWrap;
                if (e is Label) ((Label)e).style.fontSize = 10f;
            }
            else if (e.ClassListContains("unity-base-popup-field__arrow"))
            {
                e.style.right = 7f;
                e.style.top = Length.Percent(50f);
                e.style.marginTop = -6f;
            }
        });
    }

    static void StyleSearchField(TextField field)
    {
        if (field == null) return;
        field.style.marginLeft = 0f;
        field.style.marginRight = 0f;
        field.style.paddingLeft = 0f;
        field.style.paddingRight = 0f;
        WalkVisual(field, delegate (VisualElement e)
        {
            bool isLabel = e is Label && e.ClassListContains("unity-label");
            if (isLabel || e.ClassListContains("unity-text-field__label"))
            {
                e.style.display = DisplayStyle.None;
                e.style.width = 0f;
                e.style.minWidth = 0f;
                e.style.maxWidth = 0f;
                e.style.marginLeft = 0f;
                e.style.marginRight = 0f;
                e.style.paddingLeft = 0f;
                e.style.paddingRight = 0f;
            }
            else if (e.ClassListContains("unity-text-input"))
            {
                e.style.height = 28f;
                e.style.minHeight = 28f;
                e.style.paddingLeft = 8f;
                e.style.paddingRight = 8f;
                e.style.marginLeft = 0f;
                e.style.marginRight = 0f;
                e.style.flexGrow = 1f;
                e.style.width = Length.Percent(100f);
                e.style.unityTextAlign = TextAnchor.MiddleLeft;
            }
        });
    }

    static VisualElement BuildScoutPage()
    {
        VisualElement page = new VisualElement();
        page.name = "dpa-scout-window";
        float rootW = ScoutRootWidth(), rootH = ScoutRootHeight();
        if (float.IsNaN(rootW) || rootW < 200f) rootW = 1680f;
        if (float.IsNaN(rootH) || rootH < 200f) rootH = 1050f;

        float winW = Mathf.Min(1320f, rootW - 92f);
        float winH = Mathf.Min(890f, rootH - 110f);
        float minW = Mathf.Min(620f, rootW - 24f);
        float minH = Mathf.Min(480f, rootH - 90f);
        if (_scoutHasBounds)
        {
            winW = Mathf.Clamp(_scoutWinW, minW, Mathf.Max(minW, rootW - 16f));
            winH = Mathf.Clamp(_scoutWinH, minH, Mathf.Max(minH, rootH - 16f));
        }
        page.style.position = Position.Absolute;
        if (_scoutHasBounds)
        {
            page.style.left = Mathf.Clamp(_scoutWinX, 0f, Mathf.Max(0f, rootW - winW));
            page.style.top = Mathf.Clamp(_scoutWinY, 0f, Mathf.Max(0f, rootH - winH));
            page.style.marginLeft = 0f;
            page.style.marginTop = 0f;
        }
        else
        {
            page.style.left = Length.Percent(50f);
            page.style.top = Length.Percent(50f);
            page.style.marginLeft = -winW * 0.5f;
            page.style.marginTop = -winH * 0.5f;
        }
        page.style.width = winW;
        page.style.height = winH;
        page.style.backgroundColor = new StyleColor(new Color(.049f, .071f, .099f, 1f));
        page.style.borderTopLeftRadius = 10f;
        page.style.borderTopRightRadius = 10f;
        page.style.borderBottomLeftRadius = 10f;
        page.style.borderBottomRightRadius = 10f;
        page.style.borderTopWidth = 1f;
        page.style.borderBottomWidth = 1f;
        page.style.borderLeftWidth = 1f;
        page.style.borderRightWidth = 1f;
        page.style.borderTopColor = new StyleColor(new Color(0.26f, 0.34f, 0.47f, 1f));
        page.style.borderBottomColor = new StyleColor(new Color(0.26f, 0.34f, 0.47f, 1f));
        page.style.borderLeftColor = new StyleColor(new Color(0.26f, 0.34f, 0.47f, 1f));
        page.style.borderRightColor = new StyleColor(new Color(0.26f, 0.34f, 0.47f, 1f));
        page.style.overflow = Overflow.Hidden;

        // 顶部标题栏
        VisualElement head = new VisualElement();
        head.style.flexDirection = FlexDirection.Row;
        head.style.backgroundColor = new StyleColor(new Color(.12f, .16f, .21f, 1f));
        head.style.alignItems = Align.Center;
        head.style.justifyContent = Justify.SpaceBetween;
        head.style.paddingLeft = 20f;
        head.style.paddingRight = 14f;
        head.style.paddingTop = 13f;
        head.style.paddingBottom = 11f;
        head.style.borderBottomWidth = 1f;
        head.style.borderBottomColor = new StyleColor(new Color(0.17f, 0.23f, 0.33f, 1f));

        VisualElement headLeft = new VisualElement();
        headLeft.style.flexGrow = 1f;
        headLeft.style.height = Length.Percent(100f);
        headLeft.pickingMode = PickingMode.Position;
        Label title = LText("球探报告", 24, true);
        title.style.color = new StyleColor(new Color(0.96f, 0.97f, 1f, 1f));
        headLeft.Add(title);
        string session = string.IsNullOrWhiteSpace(_managedClubName) ? "球探收件箱" : _managedClubName + " · 球探收件箱";
        if (TryReadDate(out DateTime mailDay)) session += "  |  " + mailDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Label sub = LText(session, 11, false);
        sub.style.color = new StyleColor(new Color(.72f, .79f, .86f, 1f));
        sub.style.marginTop = 1f;
        headLeft.Add(sub);
        head.Add(headLeft);

        VisualElement headRight = new VisualElement();
        headRight.style.flexDirection = FlexDirection.Row;
        headRight.style.alignItems = Align.Center;

        List<string[]> rows = LoadScoutRows();
        SortScoutRows(rows, _scoutSort);
        _mailFilter = 0;

        // 俱乐部分类：全部 / 我的俱乐部 / 本期出现过的俱乐部（按名称排序）
        var clubChoices = new List<string>();
        clubChoices.Add("全部俱乐部");
        if (!string.IsNullOrEmpty(_managedClubName)) clubChoices.Add("我的俱乐部");
        var clubSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clubNames = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            string c = rows[i] != null && rows[i].Length > 2 ? (rows[i][2] ?? "").Trim() : "";
            if (c.Length > 0 && clubSeen.Add(c)) clubNames.Add(c);
        }
        clubNames.Sort(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < clubNames.Count; i++) clubChoices.Add(clubNames[i]);
        string initialClub = "全部俱乐部";
        if (_mailClub == "__MY__" && !string.IsNullOrEmpty(_managedClubName)) initialClub = "我的俱乐部";
        else if (!string.IsNullOrEmpty(_mailClub) && clubNames.Contains(_mailClub)) initialClub = _mailClub;
        else _mailClub = "";

        VisualElement settingsWrap = new VisualElement();
        settingsWrap.style.flexGrow = 1f;
        settingsWrap.style.display = DisplayStyle.None;

        VisualElement inboxWrap = new VisualElement();
        inboxWrap.style.flexGrow = 1f;
        inboxWrap.style.flexDirection = FlexDirection.Row;

        Action<bool> showInbox = null;
        Button gear = LBtn("设置", delegate { if (showInbox != null) showInbox(false); }, "ghost");
        headRight.Add(gear);
        Button close = LBtn("关闭", delegate { CloseScoutPageFromButton(); }, "ghost");
        close.tooltip = "关闭球探报告（F3）";
        close.style.marginLeft = 6f;
        headRight.Add(close);
        head.Add(headRight);

        // 左栏：消息列表
        VisualElement left = new VisualElement();
        left.style.width = Length.Percent(30f);
        left.style.minWidth = 260f;
        left.style.marginRight = 12f;
        left.style.flexShrink = 0f;
        StyleMailSurface(left, new Color(.096f, .138f, .192f, 1f));

        Label mailTitle = LText("消息", 16, true);
        mailTitle.style.color = new StyleColor(new Color(0.93f, 0.96f, 1f, 1f));
        mailTitle.style.marginLeft = 14f;
        mailTitle.style.marginTop = 11f;
        left.Add(mailTitle);

        VisualElement tabsBar = new VisualElement();
        tabsBar.style.flexDirection = FlexDirection.Row;
        tabsBar.style.alignItems = Align.Center;
        tabsBar.style.justifyContent = Justify.SpaceBetween;
        tabsBar.style.paddingLeft = 14f;
        tabsBar.style.paddingRight = 12f;
        tabsBar.style.paddingTop = 9f;
        tabsBar.style.paddingBottom = 3f;

        VisualElement tabsLeft = new VisualElement();
        tabsLeft.style.flexDirection = FlexDirection.Row;
        tabsLeft.style.alignItems = Align.Center;
        tabsLeft.style.flexGrow = 1f;
        Label tabAll = TextTab("全部", delegate { _mailFilter = 0; });
        Label tabUp = TextTab("上调", delegate { _mailFilter = 1; });
        Label tabDown = TextTab("下调", delegate { _mailFilter = 2; });
        Label tabUnread = TextTab("未读", delegate { _mailFilter = 3; });
        Label tabStory = TextTab("故事", delegate { _mailFilter = 4; });
        tabsLeft.Add(tabAll);
        tabsLeft.Add(tabUp);
        tabsLeft.Add(tabDown);
        tabsLeft.Add(tabUnread);
        tabsLeft.Add(tabStory);
        tabsLeft.style.flexWrap = Wrap.Wrap;
        tabsBar.Add(tabsLeft);

        // 原版收件箱的工具栏：放大镜/漏斗是图标，点开才出现搜索框和俱乐部筛选。
        VisualElement tabTools = new VisualElement();
        tabTools.style.flexDirection = FlexDirection.Row;
        tabTools.style.alignItems = Align.Center;
        tabTools.style.flexShrink = 0f;
        Button filterBtn = LBtn("", delegate { }, "ghost");
        filterBtn.Add(ToolIcon(false));
        filterBtn.style.width = 24f;
        filterBtn.style.height = 24f;
        filterBtn.style.paddingLeft = 0f;
        filterBtn.style.paddingRight = 0f;
        filterBtn.style.marginLeft = 2f;
        filterBtn.style.alignItems = Align.Center;
        filterBtn.style.justifyContent = Justify.Center;
        filterBtn.tooltip = "俱乐部筛选";
        Button searchBtn = LBtn("", delegate { }, "ghost");
        searchBtn.Add(ToolIcon(true));
        searchBtn.style.width = 24f;
        searchBtn.style.height = 24f;
        searchBtn.style.paddingLeft = 0f;
        searchBtn.style.paddingRight = 0f;
        searchBtn.style.marginLeft = 2f;
        searchBtn.style.alignItems = Align.Center;
        searchBtn.style.justifyContent = Justify.Center;
        searchBtn.tooltip = "搜索球员 / 俱乐部 / 联赛（回车确认）";
        tabTools.Add(filterBtn);
        tabTools.Add(searchBtn);
        tabsBar.Add(tabTools);
        left.Add(tabsBar);

        VisualElement searchPanel = new VisualElement();
        searchPanel.style.display = string.IsNullOrEmpty(_mailSearch) ? DisplayStyle.None : DisplayStyle.Flex;
        searchPanel.style.paddingLeft = 14f;
        searchPanel.style.paddingRight = 12f;
        searchPanel.style.paddingTop = 7f;
        searchPanel.style.paddingBottom = 3f;

        VisualElement searchWrap = new VisualElement();
        searchWrap.style.position = Position.Relative;
        searchWrap.style.height = 30f;
        searchWrap.style.flexGrow = 1f;
        searchWrap.style.flexShrink = 1f;
        TextField searchBox = new TextField();
        searchBox.value = _mailSearch ?? "";
        searchBox.style.height = 30f;
        searchBox.style.fontSize = 11f;
        searchBox.style.flexGrow = 1f;
        searchBox.style.marginRight = 4f;
        StyleSearchField(searchBox);
        searchWrap.Add(searchBox);
        Label searchHint = LText("搜索…", 11, false);
        searchHint.style.position = Position.Absolute;
        searchHint.style.left = 10f;
        searchHint.style.top = 7f;
        searchHint.style.color = new StyleColor(new Color(0.44f, 0.52f, 0.62f, 1f));
        searchHint.pickingMode = PickingMode.Ignore;
        searchHint.style.display = string.IsNullOrEmpty(searchBox.value) ? DisplayStyle.Flex : DisplayStyle.None;
        searchWrap.Add(searchHint);
        Button searchClose = LBtn("✕", delegate { }, "ghost");
        searchClose.style.width = 28f;
        searchClose.style.height = 30f;
        searchClose.style.paddingLeft = 0f;
        searchClose.style.paddingRight = 0f;
        searchClose.tooltip = "清除并关闭搜索";
        VisualElement searchRow = new VisualElement();
        searchRow.style.flexDirection = FlexDirection.Row;
        searchRow.style.alignItems = Align.Center;
        searchRow.style.height = 30f;
        searchRow.style.width = Length.Percent(100f);
        searchRow.Add(searchWrap);
        searchRow.Add(searchClose);
        searchPanel.Add(searchRow);
        left.Add(searchPanel);

        VisualElement clubPanel = new VisualElement();
        clubPanel.style.display = DisplayStyle.None;
        clubPanel.style.paddingLeft = 14f;
        clubPanel.style.paddingRight = 12f;
        clubPanel.style.paddingTop = 5f;
        clubPanel.style.paddingBottom = 5f;
        Label clubCap = LText("俱乐部", 9, false);
        clubCap.style.color = new StyleColor(new Color(0.5f, 0.59f, 0.7f, 1f));
        clubCap.style.marginBottom = 3f;
        clubPanel.Add(clubCap);
        VisualElement clubRow = new VisualElement();
        clubRow.style.flexDirection = FlexDirection.Row;
        clubRow.style.alignItems = Align.Center;
        DropdownField clubDrop = new DropdownField();
        var uiClubChoices = new Il2CppSystem.Collections.Generic.List<string>();
        for (int i = 0; i < clubChoices.Count; i++) uiClubChoices.Add(clubChoices[i]);
        clubDrop.choices = uiClubChoices;
        clubDrop.value = initialClub;
        clubDrop.label = "";
        clubDrop.style.flexGrow = 1f;
        clubDrop.style.minWidth = 0f;
        clubDrop.style.height = 26f;
        clubDrop.style.fontSize = 10f;
        StylePopupField(clubDrop);
        Button clubReset = LBtn("全部", delegate { }, "ghost");
        clubReset.style.width = 42f;
        clubReset.style.height = 26f;
        clubReset.style.marginLeft = 4f;
        clubRow.Add(clubDrop);
        clubRow.Add(clubReset);
        clubPanel.Add(clubRow);
        left.Add(clubPanel);

        VisualElement toolBar = new VisualElement();
        toolBar.style.flexDirection = FlexDirection.Row;
        toolBar.style.alignItems = Align.Center;
        toolBar.style.justifyContent = Justify.SpaceBetween;
        toolBar.style.paddingLeft = 14f;
        toolBar.style.paddingRight = 12f;
        toolBar.style.paddingTop = 4f;
        toolBar.style.paddingBottom = 6f;
        Button sortBtn = LBtn(ScoutSortLabel(_scoutSort), delegate { }, "ghost");
        sortBtn.style.width = 104f;
        sortBtn.style.flexShrink = 0f;
        sortBtn.tooltip = "点击切换：上调 高→低 / 上调 低→高 / 下调 高→低 / 下调 低→高 / 日期 ↓";
        Label countLbl = LText("", 10, false);
        countLbl.style.color = new StyleColor(new Color(0.5f, 0.59f, 0.7f, 1f));
        toolBar.Add(sortBtn);
        toolBar.Add(countLbl);
        left.Add(toolBar);

        ScrollView list = new ScrollView();
        list.style.flexGrow = 1f;
        list.style.width = Length.Percent(100f);
        LStyleScroll(list);
        list.contentContainer.style.width = Length.Percent(100f);
        list.contentContainer.style.flexGrow = 1f;
        list.contentContainer.style.flexDirection = FlexDirection.Column;
        list.contentContainer.style.paddingLeft = 8f;
        list.contentContainer.style.paddingRight = 8f;
        list.contentContainer.style.paddingBottom = 10f;
        left.Add(list);

        // 右栏：邮件阅读页
        ScrollView detail = new ScrollView();
        detail.style.flexGrow = 1f;
        detail.style.minWidth = 0f;
        StyleMailSurface(detail, new Color(.078f, .099f, .132f, 1f));
        LStyleScroll(detail);
        detail.contentContainer.style.paddingBottom = 24f;

        inboxWrap.Add(left);
        inboxWrap.Add(detail);

        // 设置页
        VisualElement settingsHead = new VisualElement();
        settingsHead.style.flexDirection = FlexDirection.Row;
        settingsHead.style.alignItems = Align.Center;
        settingsHead.style.justifyContent = Justify.SpaceBetween;
        settingsHead.style.paddingLeft = 20f;
        settingsHead.style.paddingRight = 16f;
        settingsHead.style.paddingTop = 12f;
        settingsHead.style.paddingBottom = 8f;
        Label setTitle = LText("引擎设置", 18, true);
        settingsHead.Add(setTitle);
        Button back = LBtn("← 返回收件箱", delegate { if (showInbox != null) showInbox(true); }, "ghost");
        settingsHead.Add(back);
        settingsWrap.Add(settingsHead);
        ScrollView settingsScroll = BuildSettingsView();
        settingsScroll.style.flexGrow = 1f;
        settingsScroll.contentContainer.style.paddingLeft = 20f;
        settingsScroll.contentContainer.style.paddingRight = 20f;
        settingsWrap.Add(settingsScroll);

        VisualElement rootBody = new VisualElement();
        rootBody.style.flexGrow = 1f;
        rootBody.style.minHeight = 0f;
        rootBody.style.paddingTop = 12f;
        rootBody.style.paddingBottom = 12f;
        rootBody.style.paddingLeft = 12f;
        rootBody.style.paddingRight = 12f;
        rootBody.Add(inboxWrap);
        rootBody.Add(settingsWrap);
        page.Add(head);
        page.Add(rootBody);

        // 拖动：按住标题栏左侧区域移动；右侧按钮不受影响
        Vector2 dragDown = Vector2.zero;
        float dragStartX = 0f, dragStartY = 0f;
        bool dragging = false;
        bool resizing = false;
        Vector2 rsDown = Vector2.zero;
        float rsW = 0f, rsH = 0f;

        // 拖动/缩放期间铺一层透明全屏接收层，鼠标移出窗口也能稳定收到 Up
        VisualElement pointerLayer = new VisualElement();
        pointerLayer.style.position = Position.Absolute;
        pointerLayer.style.left = 0f;
        pointerLayer.style.top = 0f;
        pointerLayer.style.width = Length.Percent(100f);
        pointerLayer.style.height = Length.Percent(100f);
        pointerLayer.style.backgroundColor = new StyleColor(new Color(0f, 0f, 0f, 0f));
        pointerLayer.pickingMode = PickingMode.Position;
        pointerLayer.RegisterCallback((EventCallback<PointerMoveEvent>)new Action<PointerMoveEvent>(delegate (PointerMoveEvent evt)
        {
            if (dragging)
            {
                float w = page.resolvedStyle.width;
                float h = page.resolvedStyle.height;
                float nx = dragStartX + (evt.position.x - dragDown.x);
                float ny = dragStartY + (evt.position.y - dragDown.y);
                page.style.left = Mathf.Clamp(nx, 0f, Mathf.Max(0f, rootW - w));
                page.style.top = Mathf.Clamp(ny, 0f, Mathf.Max(0f, rootH - h));
            }
            else if (resizing)
            {
                float nw = Mathf.Clamp(rsW + (evt.position.x - rsDown.x), minW, Mathf.Max(minW, rootW - _scoutWinX - 8f));
                float nh = Mathf.Clamp(rsH + (evt.position.y - rsDown.y), minH, Mathf.Max(minH, rootH - _scoutWinY - 8f));
                page.style.width = nw;
                page.style.height = nh;
            }
        }));
        pointerLayer.RegisterCallback((EventCallback<PointerUpEvent>)new Action<PointerUpEvent>(delegate (PointerUpEvent evt)
        {
            bool was = dragging || resizing;
            dragging = false;
            resizing = false;
            try { pointerLayer.RemoveFromHierarchy(); } catch { }
            if (was)
            {
                SaveScoutBounds(page);
                MaybeCollapseScout(page);
            }
        }));

        head.RegisterCallback((EventCallback<PointerDownEvent>)new Action<PointerDownEvent>(delegate (PointerDownEvent evt)
        {
            if (evt.button != 0) return;
            if (evt.target is Button) return; // 设置/关闭按钮不触发拖动
            SaveScoutBounds(page);
            page.style.marginLeft = 0f;
            page.style.marginTop = 0f;
            page.style.left = _scoutWinX;
            page.style.top = _scoutWinY;
            dragDown = new Vector2(evt.position.x, evt.position.y);
            dragStartX = _scoutWinX;
            dragStartY = _scoutWinY;
            dragging = true;
            resizing = false;
            if (pointerLayer.parent == null) _scoutOverlayRoot.Add(pointerLayer);
            evt.StopPropagation();
        }));

        // 右下角缩放柄
        Label grip = LText("◢", 11, false);
        grip.style.position = Position.Absolute;
        grip.style.right = 3f;
        grip.style.bottom = 1f;
        grip.style.width = 18f;
        grip.style.height = 18f;
        grip.style.color = new StyleColor(new Color(0.55f, 0.68f, 0.84f, 0.85f));
        grip.style.unityTextAlign = TextAnchor.LowerRight;
        grip.tooltip = "拖动缩放窗口";
        page.Add(grip);
        grip.RegisterCallback((EventCallback<PointerDownEvent>)new Action<PointerDownEvent>(delegate (PointerDownEvent evt)
        {
            if (evt.button != 0) return;
            SaveScoutBounds(page);
            page.style.marginLeft = 0f;
            page.style.marginTop = 0f;
            page.style.left = _scoutWinX;
            page.style.top = _scoutWinY;
            rsDown = new Vector2(evt.position.x, evt.position.y);
            rsW = page.resolvedStyle.width;
            rsH = page.resolvedStyle.height;
            resizing = true;
            dragging = false;
            if (pointerLayer.parent == null) _scoutOverlayRoot.Add(pointerLayer);
            evt.StopPropagation();
        }));

        showInbox = delegate (bool inbox)
        {
            inboxWrap.style.display = inbox ? DisplayStyle.Flex : DisplayStyle.None;
            settingsWrap.style.display = inbox ? DisplayStyle.None : DisplayStyle.Flex;
        };

        List<string[]> viewRows = new List<string[]>();
        List<VisualElement> mailCards = new List<VisualElement>();
        List<VisualElement> unreadDots = new List<VisualElement>();
        string selectedKey = null;

        Action paintFilters = null;
        paintFilters = delegate
        {
            PaintTextTab(tabAll, _mailFilter == 0);
            PaintTextTab(tabUp, _mailFilter == 1);
            PaintTextTab(tabDown, _mailFilter == 2);
            PaintTextTab(tabUnread, _mailFilter == 3);
            PaintTextTab(tabStory, _mailFilter == 4);
        };

        Action<int, bool> selectMail = null;
        selectMail = delegate (int idx, bool markRead)
        {
            if (idx >= 0 && idx < viewRows.Count) selectedKey = MailKey(viewRows[idx]);
            else selectedKey = null;
            for (int k = 0; k < mailCards.Count; k++)
            {
                VisualElement c = mailCards[k];
                bool on = k == idx;
                c.style.backgroundColor = new StyleColor(on ? new Color(.20f, .28f, .36f, 1f) : new Color(0f, 0f, 0f, 0f));
                c.style.borderLeftWidth = on ? 3f : 0f;
                c.style.borderLeftColor = new StyleColor(new Color(0.42f, 0.66f, 1f, 1f));
            }
            if (idx >= 0 && idx < viewRows.Count)
            {
                if (markRead) _readMailKeys.Add(MailKey(viewRows[idx]));
                if (idx < unreadDots.Count && unreadDots[idx] != null && _readMailKeys.Contains(MailKey(viewRows[idx])))
                    unreadDots[idx].style.visibility = Visibility.Hidden;
                FillMailDetail(detail, viewRows, idx);
            }
            else
            {
                FillMailDetail(detail, viewRows, -1);
            }
        };

        Action applySearch = null;
        Action rebuildList = null;
        rebuildList = delegate
        {
            string keepKey = selectedKey;
            try { list.Clear(); } catch { try { list.contentContainer.Clear(); } catch { } }
            try { list.scrollOffset = Vector2.zero; } catch { }
            mailCards.Clear();
            unreadDots.Clear();
            viewRows.Clear();

            for (int i = 0; i < rows.Count; i++)
            {
                string[] r = rows[i];
                int d = ParseP(r[7]) - ParseP(r[6]);
                if (_mailFilter == 1 && d <= 0) continue;
                if (_mailFilter == 2 && d >= 0) continue;
                if (_mailFilter == 3 && _readMailKeys.Contains(MailKey(r))) continue;
                if (_mailFilter == 4 && r[14] != "3") continue;
                if (!MailMatchesClub(r, _mailClub)) continue;
                if (!MailMatchesSearch(r, _mailSearch)) continue;
                viewRows.Add(r);
            }
            SortScoutRows(viewRows, _scoutSort);
            countLbl.text = viewRows.Count + " 封"
                + ((!string.IsNullOrEmpty(_mailSearch) || !string.IsNullOrEmpty(_mailClub)) ? " / 共 " + rows.Count : "");

            if (viewRows.Count == 0)
            {
                VisualElement empty = new VisualElement();
                empty.style.width = Length.Percent(100f);
                empty.style.paddingTop = 40f;
                empty.style.alignItems = Align.Center;
                Label e1 = LText("没有符合条件的邮件", 13, false);
                e1.style.color = new StyleColor(new Color(0.62f, 0.70f, 0.80f, 1f));
                empty.Add(e1);
                Label e2 = LText("换一个搜索词，或切到“全部”。", 10, false);
                e2.style.color = new StyleColor(new Color(0.45f, 0.53f, 0.63f, 1f));
                e2.style.marginTop = 4f;
                empty.Add(e2);
                list.Add(empty);
                selectMail(-1, false);
                return;
            }

            string lastGroup = null;
            bool groupByDate = _scoutSort == 0;
            for (int i = 0; i < viewRows.Count; i++)
            {
                string[] r = viewRows[i];
                int idx = i;
                ScoutProfile sp = ScoutFor(r);
                string grp = MailDateGroup(r[0]);
                if (groupByDate && grp != lastGroup)
                {
                    Label gh = LText(grp, 10, true);
                    gh.style.width = Length.Percent(100f);
                    gh.style.flexShrink = 0f;
                    gh.style.color = new StyleColor(new Color(0.52f, 0.62f, 0.76f, 1f));
                    gh.style.marginLeft = 6f;
                    gh.style.marginTop = i == 0 ? 4f : 12f;
                    gh.style.marginBottom = 4f;
                    list.Add(gh);
                    lastGroup = grp;
                }

                VisualElement card = new VisualElement();
                card.style.width = Length.Percent(100f);
                card.style.flexShrink = 0f;
                card.style.paddingLeft = 10f;
                card.style.paddingRight = 8f;
                card.style.paddingTop = 8f;
                card.style.paddingBottom = 8f;
                card.style.marginBottom = 1f;
                card.style.borderBottomWidth = 1f;
                card.style.borderBottomColor = new StyleColor(new Color(.22f, .28f, .35f, 1f));
                card.style.borderTopLeftRadius = 4f;
                card.style.borderTopRightRadius = 4f;
                card.style.borderBottomLeftRadius = 4f;
                card.style.borderBottomRightRadius = 4f;
                card.style.borderLeftWidth = 2f;
                card.style.borderLeftColor = new StyleColor(new Color(MailKindColor(r).r, MailKindColor(r).g, MailKindColor(r).b, 0.55f));
                mailCards.Add(card);

                VisualElement top = new VisualElement();
                top.style.flexDirection = FlexDirection.Row;
                top.style.alignItems = Align.Center;
                top.style.justifyContent = Justify.SpaceBetween;
                VisualElement byline = new VisualElement();
                byline.style.flexDirection = FlexDirection.Row;
                byline.style.alignItems = Align.Center;
                byline.style.flexShrink = 1f;
                VisualElement scoutMini = FaceBox(ScoutAvatar(sp), sp == null ? "球" : sp.Name.Substring(0, 1), 29f);
                scoutMini.style.marginRight = 5f;
                byline.Add(scoutMini);
                Label sender = LText(ScoutLabel(sp), 11, false);
                sender.style.color = new StyleColor(new Color(.72f, .78f, .85f, 1f));
                byline.Add(sender);
                top.Add(byline);
                VisualElement rightMeta = new VisualElement();
                rightMeta.style.flexDirection = FlexDirection.Row;
                rightMeta.style.alignItems = Align.Center;
                rightMeta.style.flexShrink = 0f;
                rightMeta.Add(KindBadge(r));
                Label dt = LText(r[0].Length >= 10 ? r[0].Substring(5, 5) : r[0], 9, false);
                dt.style.color = new StyleColor(new Color(0.46f, 0.55f, 0.66f, 1f));
                dt.style.marginLeft = 5f;
                rightMeta.Add(dt);
                VisualElement dot = new VisualElement();
                dot.style.width = 6f;
                dot.style.height = 6f;
                dot.style.borderTopLeftRadius = 3f;
                dot.style.borderTopRightRadius = 3f;
                dot.style.borderBottomLeftRadius = 3f;
                dot.style.borderBottomRightRadius = 3f;
                dot.style.backgroundColor = new StyleColor(new Color(0.36f, 0.66f, 1f, 1f));
                dot.style.marginLeft = 6f;
                bool unread = !_readMailKeys.Contains(MailKey(r));
                dot.style.visibility = unread ? Visibility.Visible : Visibility.Hidden;
                rightMeta.Add(dot);
                top.Add(rightMeta);
                card.Add(top);

                string tag = r[8].Length > 0 ? r[8] : "潜力评估";
                Label subj = LText((string.IsNullOrEmpty(r[1]) ? "球员" : r[1]) + " · " + tag, 15, true);
                subj.style.whiteSpace = WhiteSpace.Normal;
                subj.style.color = new StyleColor(new Color(0.92f, 0.95f, 1f, 1f));
                subj.style.marginTop = 2f;
                card.Add(subj);

                Label pv = LText(MailPreview(r), 10, false);
                pv.style.whiteSpace = WhiteSpace.Normal;
                pv.style.color = new StyleColor(new Color(0.55f, 0.64f, 0.75f, 1f));
                pv.style.marginTop = 2f;
                card.Add(pv);

                unreadDots.Add(dot);
                try { card.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { selectMail(idx, true); })); } catch { }
                list.Add(card);
            }

            int pick = -1;
            bool openPending = false;
            if (!string.IsNullOrEmpty(_pendingMailKey))
            {
                for (int i = 0; i < viewRows.Count; i++)
                    if (MailKey(viewRows[i]) == _pendingMailKey) { pick = i; openPending = true; break; }
                _pendingMailKey = "";
            }
            if (pick < 0 && !string.IsNullOrEmpty(keepKey))
            {
                for (int i = 0; i < viewRows.Count; i++)
                    if (MailKey(viewRows[i]) == keepKey) { pick = i; break; }
            }
            selectMail(pick >= 0 ? pick : 0, openPending);
        };

        bool searchOpen = !string.IsNullOrEmpty(_mailSearch);
        bool clubOpen = false;

        Action paintTools = null;
        paintTools = delegate
        {
            bool sOn = searchOpen || !string.IsNullOrEmpty(_mailSearch);
            bool cOn = clubOpen || !string.IsNullOrEmpty(_mailClub);
            searchBtn.style.backgroundColor = new StyleColor(sOn
                ? new Color(0.20f, 0.34f, 0.52f, 0.95f)
                : new Color(0f, 0f, 0f, 0f));
            filterBtn.style.backgroundColor = new StyleColor(cOn
                ? new Color(0.20f, 0.34f, 0.52f, 0.95f)
                : new Color(0f, 0f, 0f, 0f));
            searchBtn.style.color = new StyleColor(sOn
                ? new Color(0.96f, 0.98f, 1f, 1f)
                : new Color(0.58f, 0.67f, 0.78f, 1f));
            filterBtn.style.color = new StyleColor(cOn
                ? new Color(0.96f, 0.98f, 1f, 1f)
                : new Color(0.58f, 0.67f, 0.78f, 1f));
            TintToolIcon(searchBtn, sOn ? new Color(0.96f, 0.98f, 1f, 1f) : new Color(0.58f, 0.67f, 0.78f, 1f));
            TintToolIcon(filterBtn, cOn ? new Color(0.96f, 0.98f, 1f, 1f) : new Color(0.58f, 0.67f, 0.78f, 1f));
        };

        applySearch = delegate
        {
            _mailSearch = (searchBox.value ?? "").Trim();
            string c = clubDrop.value ?? "全部俱乐部";
            if (c == "全部俱乐部") _mailClub = "";
            else if (c == "我的俱乐部") _mailClub = "__MY__";
            else _mailClub = c;
            rebuildList();
            paintTools();
        };

        try
        {
            searchBtn.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate
            {
                if (!searchOpen)
                {
                    searchOpen = true;
                    clubOpen = false;
                    searchPanel.style.display = DisplayStyle.Flex;
                    clubPanel.style.display = DisplayStyle.None;
                    paintTools();
                    try { searchBox.Focus(); } catch { }
                }
                else
                {
                    applySearch();
                }
            }));
        }
        catch { }
        try
        {
            filterBtn.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate
            {
                clubOpen = !clubOpen;
                if (clubOpen)
                {
                    searchOpen = false;
                    searchPanel.style.display = DisplayStyle.None;
                    clubPanel.style.display = DisplayStyle.Flex;
                }
                else
                {
                    clubPanel.style.display = DisplayStyle.None;
                }
                paintTools();
            }));
        }
        catch { }
        try
        {
            searchBox.RegisterCallback((EventCallback<KeyDownEvent>)new Action<KeyDownEvent>(delegate (KeyDownEvent evt)
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
                {
                    applySearch();
                    evt.StopPropagation();
                }
            }));
        }
        catch { }
        try
        {
            searchBox.RegisterCallback((EventCallback<ChangeEvent<string>>)new Action<ChangeEvent<string>>(delegate (ChangeEvent<string> evt)
            {
                try { searchHint.style.display = string.IsNullOrEmpty(evt.newValue) ? DisplayStyle.Flex : DisplayStyle.None; } catch { }
            }));
        }
        catch { }
        try
        {
            clubDrop.RegisterCallback((EventCallback<ChangeEvent<string>>)new Action<ChangeEvent<string>>(delegate (ChangeEvent<string> evt)
            {
                applySearch();
            }));
        }
        catch { }
        try
        {
            searchClose.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate
            {
                searchBox.value = "";
                _mailSearch = "";
                searchOpen = false;
                searchPanel.style.display = DisplayStyle.None;
                searchHint.style.display = DisplayStyle.Flex;
                rebuildList();
                paintTools();
            }));
        }
        catch { }
        try
        {
            clubReset.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate
            {
                clubDrop.value = "全部俱乐部";
                applySearch();
                paintTools();
            }));
        }
        catch { }

        Action cycleSort = null;
        cycleSort = delegate
        {
            _scoutSort = (_scoutSort + 1) % 5;
            sortBtn.text = ScoutSortLabel(_scoutSort);
            SortScoutRows(rows, _scoutSort);
            rebuildList();
        };
        try { sortBtn.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { if (cycleSort != null) cycleSort(); })); } catch { }
        sortBtn.text = ScoutSortLabel(_scoutSort);

        try { tabAll.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { if (paintFilters != null) paintFilters(); if (rebuildList != null) rebuildList(); })); } catch { }
        try { tabUp.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { if (paintFilters != null) paintFilters(); if (rebuildList != null) rebuildList(); })); } catch { }
        try { tabDown.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { if (paintFilters != null) paintFilters(); if (rebuildList != null) rebuildList(); })); } catch { }
        try { tabUnread.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { if (paintFilters != null) paintFilters(); if (rebuildList != null) rebuildList(); })); } catch { }
        try { tabStory.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate { paintFilters(); rebuildList(); })); } catch { }

        paintFilters();
        paintTools();
        rebuildList();
        try { DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 收件箱已构建 rows=" + viewRows.Count + " scouts=" + ScoutProfiles().Count + " playerFace=" + (_playerFaceTex != null)); } catch { }
        return page;
    }

    static int _scoutSection;


    // ============ 设置分类：引擎状态 + 全部开关（自生活页调试卡迁入） ============
    static ScrollView BuildSettingsView()
    {
        ScrollView v = new ScrollView();
        v.style.flexGrow = 1f;
        LStyleScroll(v);
        FillSettings(v, includePreviews: true);
        return v;
    }

    // 设置内容（供 F3 窗口与生活页调试分类共用）
    static void FillSettings(VisualElement v, bool includePreviews = false)
    {
        Label status = LText(EngineStatusText(), 13, false);
        status.style.whiteSpace = WhiteSpace.Normal;
        status.style.color = new StyleColor(new Color(0.62f, 0.72f, 0.85f, 1f));
        status.style.marginBottom = 8f;
        v.Add(status);

        AddSectionTitle(v, "引擎核心");
        AddToggleRow(v, "引擎总开关", DynamicPaConfig.Enabled, "关闭后引擎不读取、不写入任何球员数据，全部功能停用");
        AddToggleRow(v, "潜力写入存档", DynamicPaConfig.EnableWrites, "关闭后引擎只读——所有调整只写进报告，不改存档数据");
        AddScopeRow(v);

        AddSectionTitle(v, "评估行为");
        AddToggleRow(v, "PA 下调", DynamicPaConfig.AllowDecrease, "允许符合常规样本、冷却及保护条件的成年球员下调。");
        AddToggleRow(v, "比赛情报故事评估", DynamicPaConfig.ObserveStories, "12 类故事在有本档逐场情报时进入对照评估。");
        AddToggleRow(v, "叙事邮件暂存", DynamicPaConfig.MailOutbox, "变动邮件按月暂存；F3 收件箱按游戏原生邮件版式阅读全文");

        AddSectionTitle(v, "数据工具（调试用，可保持默认）");
        AddToggleRow(v, "数据探针", DynamicPaConfig.ProbeEnabled, "采集生日/伤病/位置的内存原始字节到配置目录下的 FM27DynamicPA\\probe，供偏移校准");
        AddToggleRow(v, "F3 球探窗口", DynamicPaConfig.ScoutTab, "关闭后 F3 不再打开球探报告窗口");
        AddSectionTitle(v, "收件箱与本队通知");
        AddToggleRow(v, "显示悬浮球", DynamicPaConfig.FloatBall, "默认开启。隐藏悬浮球及本队浮动提示后，仍可按 F3 打开收件箱");
        AddToggleRow(v, "PA 提示动效", DynamicPaConfig.FloatingPaMotion, "关闭后正式提示显示静态卡片，原版光圈仍呼吸");
        if (includePreviews) AddMotionPreviews(v);
        AddToggleRow(v, "显示精确 PA", DynamicPaConfig.ShowExactReportPa, "默认只显示方向及幅度，开启后显示前后潜力值");
        AddToggleRow(v, "关闭即销毁窗口", DynamicPaConfig.CloseForSession, "点关闭按钮后销毁本次窗口；按 F3 可重新打开。关闭则只隐藏");
        AddActionRow(v, "重建基准", "刷新当前采样基准，保留已用配额（可用于范围变更后刷新）", delegate { ResetBaseline(keepHistory: true); });
    }

    static void AddMotionPreviews(VisualElement host)
    {
        var row = NewCard(host, 6f);
        row.Add(LText("预览四种旋转动效", 13, true));
        var detail = LText("手动预览始终播放动效。请保持「显示悬浮球」开启，按 F3 返回设置。", 11, false);
        detail.style.whiteSpace = WhiteSpace.Normal;
        detail.style.color = new StyleColor(new Color(.62f, .72f, .85f, 1f));
        detail.style.marginBottom = 5f;
        row.Add(detail);
        var actions = new VisualElement();
        actions.style.flexDirection = FlexDirection.Row;
        actions.style.flexWrap = Wrap.Wrap;
        foreach (var item in new[] { ("普通上调", false, true), ("普通下调", false, false), ("上调故事", true, true), ("下调故事", true, false) })
        {
            var button = LBtn(item.Item1, () => PreviewPaMotion(item.Item1, item.Item2, item.Item3), "ghost");
            button.style.marginRight = 5f;
            actions.Add(button);
        }
        row.Add(actions);
    }

    static void PreviewPaMotion(string label, bool story, bool up)
    {
        if (!DynamicPaConfig.FloatBall.Value || !DynamicPaConfig.Enabled.Value || !DynamicPaConfig.MailOutbox.Value
            || !_scoutCareerVisible || ActiveSaveBarrier.State != PaSaveBarrier.Phase.Open) return;
        HideScoutPage();
        ShowPaToast(new PaToast
        {
            Preview = true, PreviewName = label, Story = story, From = 150, To = up ? 151 : 149,
            Category = label, Tag = label, Title = "本队球探提示 · " + label,
            Meta = string.IsNullOrWhiteSpace(_managedClubName) ? "浮动提示预览" : _managedClubName,
            Body = "这条预览用于检查原版悬浮球与提示卡的动态显示。"
        });
    }

    // 供生活页 → 设置 → 调试 调用（LifeBridge 反射调用，避免程序集互相引用）
    public static void BuildLifeSettings(VisualElement host)
    {
        try
        {
            if (host == null) return;
            var old = host.Q<VisualElement>("dpa-life-settings");
            if (old != null) old.RemoveFromHierarchy();
            VisualElement wrap = new VisualElement();
            wrap.name = "dpa-life-settings";
            host.Add(wrap);
            FillSettings(wrap);
        }
        catch (Exception ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA UI: 生活页设置绘制失败 " + ex.Message);
        }
    }

    static void AddSectionTitle(VisualElement host, string text)
    {
        Label l = LText("■ " + text, 15, true);
        l.style.color = new StyleColor(new Color(0.85f, 0.73f, 0.42f, 1f));
        l.style.marginTop = 8f;
        l.style.marginBottom = 4f;
        host.Add(l);
    }

    // 一行开关：名称+说明（左）｜当前状态徽标｜点击动作（右）
    static void AddToggleRow(VisualElement host, string title, BepInEx.Configuration.ConfigEntry<bool> entry, string desc)
    {
        VisualElement card = NewCard(host, 6f);
        VisualElement row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        card.Add(row);

        VisualElement left = new VisualElement();
        left.style.flexGrow = 1f;
        Label name = LText(title, 14, false);
        name.style.color = new StyleColor(new Color(0.87f, 0.91f, 0.96f, 1f));
        name.style.whiteSpace = WhiteSpace.Normal;
        Label d = LText(desc, 11, false);
        d.style.color = new StyleColor(new Color(0.55f, 0.63f, 0.75f, 1f));
        d.style.whiteSpace = WhiteSpace.Normal;
        left.Add(name);
        left.Add(d);

        Label badge = LText("", 13, false);
        badge.style.marginRight = 14f;
        Label act = LText("", 13, false);
        act.style.color = new StyleColor(new Color(0.45f, 0.9f, 0.55f, 1f));
        Action paint = delegate
        {
            bool on = entry.Value;
            badge.text = on ? "当前 开" : "当前 关";
            badge.style.color = new StyleColor(on ? new Color(0.35f, 0.85f, 0.45f, 1f) : new Color(0.55f, 0.6f, 0.68f, 1f));
            act.text = on ? "点击关闭" : "点击开启";
        };
        paint();
        badge.pickingMode = PickingMode.Ignore;
        act.pickingMode = PickingMode.Ignore;

        row.Add(left);
        row.Add(badge);
        row.Add(act);
        try
        {
            row.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate
            {
                entry.Value = !entry.Value;
                DynamicPaConfig.File.Save();
                paint();
                DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: " + title + " → " + (entry.Value ? "开" : "关"));
            }));
        }
        catch { }
    }

    // 范围行：仅本队 / 全库（切换会重建基准）
    static void AddScopeRow(VisualElement host)
    {
        VisualElement card = NewCard(host, 6f);
        VisualElement row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        card.Add(row);

        VisualElement left = new VisualElement();
        left.style.flexGrow = 1f;
        Label name = LText("评估范围", 14, false);
        name.style.color = new StyleColor(new Color(0.87f, 0.91f, 0.96f, 1f));
        Label d = LText("切换后自动重建基准，下个自然月生效", 11, false);
        d.style.color = new StyleColor(new Color(0.55f, 0.63f, 0.75f, 1f));
        left.Add(name);
        left.Add(d);

        Label badge = LText("", 13, false);
        badge.style.marginRight = 14f;
        Label act = LText("", 13, false);
        act.style.color = new StyleColor(new Color(0.45f, 0.9f, 0.55f, 1f));
        Action paint = delegate
        {
            bool club = DynamicPaConfig.OnlyManagedClub.Value;
            badge.text = club ? "当前 仅本队" : "当前 全库";
            badge.style.color = new StyleColor(club ? new Color(0.85f, 0.73f, 0.42f, 1f) : new Color(0.35f, 0.85f, 0.45f, 1f));
            act.text = club ? "点击改全库" : "点击改仅本队";
        };
        paint();
        badge.pickingMode = PickingMode.Ignore;
        act.pickingMode = PickingMode.Ignore;

        row.Add(left);
        row.Add(badge);
        row.Add(act);
        try
        {
            row.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate
            {
                DynamicPaConfig.ToggleScope();
                paint();
            }));
        }
        catch { }
    }

    // 动作行：立即执行类操作（重建基准等）
    static void AddActionRow(VisualElement host, string title, string desc, Action action)
    {
        VisualElement card = NewCard(host, 6f);
        VisualElement row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        card.Add(row);

        VisualElement left = new VisualElement();
        left.style.flexGrow = 1f;
        Label name = LText(title, 14, false);
        name.style.color = new StyleColor(new Color(0.87f, 0.91f, 0.96f, 1f));
        Label d = LText(desc, 11, false);
        d.style.color = new StyleColor(new Color(0.55f, 0.63f, 0.75f, 1f));
        d.style.whiteSpace = WhiteSpace.Normal;
        left.Add(name);
        left.Add(d);

        Label act = LText("点击执行", 13, false);
        act.style.color = new StyleColor(new Color(0.45f, 0.9f, 0.55f, 1f));
        act.pickingMode = PickingMode.Ignore;

        row.Add(left);
        row.Add(act);
        try
        {
            row.RegisterCallback((EventCallback<ClickEvent>)new Action<ClickEvent>(delegate
            {
                action();
                DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA: " + title + "（设置页手动触发）");
            }));
        }
        catch { }
    }

    static string EngineStatusText()
    {
        try
        {
            DateTime d;
            return "引擎状态：" + (_busy != 0 ? "评估中" : "空闲")
                + (ActiveSaveBarrier.State == PaSaveBarrier.Phase.Saving ? "  正在保存，PA 暂停写入"
                    : ActiveSaveBarrier.State == PaSaveBarrier.Phase.NeedsReload ? "  保存身份待对账，请重新读档" : "")
                + "  版本校验：" + (_profileOk ? "通过" : "未通过——只读停用")
                + "  比赛日：" + (TryReadDate(out d) ? d.ToString("yyyy-MM-dd") : "-")
                + "\n范围：" + (DynamicPaConfig.OnlyManagedClub.Value ? "仅本队" : "全库")
                + "  俱乐部：" + (_managedClubUid == 0 ? "待确认（本队评估与提示暂停）" : _managedClubName)
                + "  基准月份：" + (_baselineMonth ?? _lastMonth ?? "-")
                + "  已记录球员：" + _snapshots.Count
                + "\n本会话累计：写入 " + _writesThisSession + "  叙事触发 " + _storiesThisSession + "  邮件暂存 " + _outboxThisSession;
        }
        catch
        {
            return "引擎状态：初始化中——进档后数秒刷新。";
        }
    }

    static int ParseP(string s)
    {
        int v;
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        return v;
    }

    static void FillDetail(VisualElement detail, List<string[]> rows, int idx)
    {
        detail.Clear();
        if (idx < 0 || idx >= rows.Count)
        {
            VisualElement c0 = NewCard(detail, 8f);
            Label empty = LText("左侧选择一条记录查看球探报告全文。", 13, false);
            empty.style.whiteSpace = WhiteSpace.Normal;
            c0.Add(empty);
            return;
        }
        string[] r = rows[idx];
        bool up = ParseP(r[7]) >= ParseP(r[6]);
        VisualElement card = NewCard(detail, 8f);

        Label title = LText(string.IsNullOrEmpty(r[1]) ? "球员" : r[1], 19, true);
        title.style.whiteSpace = WhiteSpace.Normal;
        title.style.marginBottom = 2f;
        card.Add(title);

        Label meta = LText(r[2] + "  ·  " + r[3] + "  ·  " + AgeText(r[4]) + "  ·  " + r[5], 12, false);
        meta.style.color = new StyleColor(new Color(0.62f, 0.72f, 0.85f, 1f));
        meta.style.whiteSpace = WhiteSpace.Normal;
        card.Add(meta);

        Label dl = LText((up ? "▲ 潜力 " : "▼ 潜力 ") + r[6] + " → " + r[7], 15, true);
        dl.style.color = new StyleColor(up ? new Color(0.4f, 0.86f, 0.52f, 1f) : new Color(0.93f, 0.45f, 0.38f, 1f));
        dl.style.marginTop = 6f;
        card.Add(dl);

        if (r[8].Length > 0)
        {
            Label tagL = LText("【" + r[8] + "】", 13, false);
            tagL.style.color = new StyleColor(new Color(0.86f, 0.74f, 0.42f, 1f));
            tagL.style.marginTop = 4f;
            card.Add(tagL);
        }

        Label body = LText(r[9].Length > 0 ? r[9] : "（评估组报告全文暂缺）", 14, false);
        body.style.color = new StyleColor(new Color(0.87f, 0.91f, 0.96f, 1f));
        body.style.whiteSpace = WhiteSpace.Normal;
        body.style.marginTop = 8f;
        card.Add(body);
    }

    static double ParseD(string s)
    {
        double v;
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        return v;
    }

    static string PositionFlavor(string pos)
    {
        if (pos == "GK") return "站位、出击判断和手抛球后的第一脚";
        if (pos == "WB" || pos.StartsWith("D")) return "对抗、补位和后场出球";
        if (pos == "AM" || pos == "AML" || pos == "AMR" || pos == "ST") return "跑位、第一脚触球和禁区里的选择";
        if (pos.StartsWith("M")) return "接球前的观察、转身和向前传球";
        return "无球跑动、对抗和决策";
    }

    // 把“数据正确”翻译成球探会写的话；避免每封邮件都像模板。
    static List<string> BuildMailNarrative(string[] row, string name, string club, string comp, int delta)
    {
        var paragraphs = new List<string>();
        string direction = delta > 0 ? "上调" : "下调";
        paragraphs.Add("潜力评估组已" + direction + name + "的潜力上限 " + Math.Abs(delta) + " 点。"
            + "报告归属 " + club + "，累计统计来源标记为 " + comp + "。");
        if (int.TryParse(row[12], NumberStyles.None, CultureInfo.InvariantCulture, out int rated)
            && int.TryParse(row[13], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
            && rated > 0 && minutes > 0)
        {
            paragraphs.Add("本次评估窗口包含 " + rated + " 场带评分记录、" + minutes + " 分钟出场。");
        }
        if (double.TryParse(row[15], NumberStyles.Float, CultureInfo.InvariantCulture, out double gap)
            && double.IsFinite(gap))
        {
            paragraphs.Add("引擎记录的评分偏离为 "
                + gap.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + "。");
        }
        if (row[14] == "3" && !string.IsNullOrWhiteSpace(row[8]))
        {
            paragraphs.Add("本次归档关联旧版故事「" + row[8]
                + "」。现有归档提供评估结果与汇总样本；逐场证据须从原生比赛界面核对。");
        }
        return paragraphs;
    }

    static void StyleMailSurface(VisualElement view, Color background)
    {
        view.style.backgroundColor = new StyleColor(background);
        view.style.borderTopLeftRadius = view.style.borderTopRightRadius = 8f;
        view.style.borderBottomLeftRadius = view.style.borderBottomRightRadius = 8f;
        view.style.borderTopWidth = view.style.borderRightWidth = view.style.borderBottomWidth = view.style.borderLeftWidth = 1f;
        var edge = new StyleColor(new Color(.29f, .35f, .42f, 1f));
        view.style.borderTopColor = view.style.borderRightColor = view.style.borderBottomColor = view.style.borderLeftColor = edge;
        view.style.overflow = Overflow.Hidden;
    }

    static void FillMailDetail(VisualElement detail, List<string[]> rows, int idx, bool preview = false)
    {
        detail.Clear();
        var readingBar = new VisualElement();
        readingBar.style.flexDirection = FlexDirection.Row;
        readingBar.style.justifyContent = Justify.SpaceBetween;
        readingBar.style.alignItems = Align.Center;
        readingBar.style.paddingLeft = 17f;
        readingBar.style.paddingRight = 14f;
        readingBar.style.minHeight = 37f;
        readingBar.style.backgroundColor = new StyleColor(new Color(.126f, .165f, .214f, 1f));
        readingBar.Add(LText(preview ? "样式演示  |  不计入球探邮件" : "收件人  ·  主教练", 11, false));
        if (preview)
            readingBar.Add(LBtn("关闭预览", () => FillMailDetail(detail, new List<string[]>(), -1), "ghost"));
        detail.Add(readingBar);

        if (idx < 0 || idx >= rows.Count)
        {
            var empty = new VisualElement();
            empty.style.marginLeft = 22f;
            empty.style.marginRight = 22f;
            empty.style.marginTop = 24f;
            empty.style.paddingLeft = 20f;
            empty.style.paddingTop = 20f;
            empty.style.paddingBottom = 16f;
            empty.style.alignItems = Align.FlexStart;
            StyleMailSurface(empty, new Color(.10f, .133f, .176f, 1f));
            empty.Add(LText("暂无选中的球探报告", 20, true));
            var stylePreview = LBtn("查看报告样式", () =>
            {
                string date = TryReadDate(out DateTime day) ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
                string[] example = { date, "示例球员", "", "", "", "", "150", "151", "潜力上调", "", "", "", "", "", "2", "", "" };
                FillMailDetail(detail, new List<string[]> { example }, 0, preview: true);
            }, "ghost");
            stylePreview.style.marginTop = 12f;
            empty.Add(stylePreview);
            detail.Add(empty);
            return;
        }

        string[] row = rows[idx];
        ScoutProfile scout = ScoutFor(row);
        int delta = ParseP(row[7]) - ParseP(row[6]);
        bool up = delta > 0;
        string name = string.IsNullOrWhiteSpace(row[1]) ? "球员" : row[1];
        string club = string.IsNullOrWhiteSpace(row[2]) ? (preview ? "示例俱乐部" : "自由身") : row[2];
        string comp = string.IsNullOrWhiteSpace(row[3]) ? "赛事待核对" : row[3];
        string tag = string.IsNullOrWhiteSpace(row[8]) ? "潜力评估" : row[8];
        string uid = row[10];
        var accent = up ? new Color(.52f, .90f, .81f, 1f) : new Color(1f, .79f, .53f, 1f);

        var sender = new VisualElement();
        sender.style.flexDirection = FlexDirection.Row;
        sender.style.alignItems = Align.Center;
        sender.style.paddingLeft = 23f;
        sender.style.paddingRight = 22f;
        sender.style.paddingTop = 15f;
        sender.style.paddingBottom = 15f;
        sender.style.backgroundColor = new StyleColor(new Color(.235f, .255f, .287f, 1f));
        sender.style.borderBottomWidth = 2f;
        sender.style.borderBottomColor = new StyleColor(new Color(.58f, .47f, .35f, 1f));
        var scoutPicture = FaceBox(ScoutAvatar(scout), "球", 76f);
        scoutPicture.style.flexShrink = 0f;
        scoutPicture.style.marginRight = 16f;
        sender.Add(scoutPicture);
        var subject = new VisualElement();
        subject.style.flexGrow = 1f;
        subject.style.minWidth = 0f;
        var scoutName = LText(ScoutLabel(scout), 13, true);
        scoutName.style.color = new StyleColor(new Color(.79f, .84f, .89f, 1f));
        subject.Add(scoutName);
        var title = LText(name + " · " + tag, 24, true);
        title.style.whiteSpace = WhiteSpace.Normal;
        subject.Add(title);
        sender.Add(subject);
        var dateStamp = LText(row[0], 11, false);
        dateStamp.style.alignSelf = Align.FlexStart;
        dateStamp.style.marginLeft = 12f;
        sender.Add(dateStamp);
        detail.Add(sender);

        var body = new VisualElement();
        body.style.paddingLeft = 22f;
        body.style.paddingRight = 22f;
        body.style.paddingTop = 20f;
        detail.Add(body);
        if (preview)
            AddMailPara(body, "当前生涯尚无实际潜力变动邮件。此处用于检查球探头像、球员卡和证据区域的布局。", 0f);
        else
            AddMailPara(body, name + "的长期潜力评估已" + (up ? "上调 " : "下调 ") + Math.Abs(delta) + " 点。", 0f);

        var report = new VisualElement();
        StyleMailSurface(report, new Color(.105f, .146f, .19f, 1f));
        report.style.marginTop = 15f;
        body.Add(report);
        var playerCard = new VisualElement();
        playerCard.style.flexDirection = FlexDirection.Row;
        playerCard.style.justifyContent = Justify.SpaceBetween;
        playerCard.style.alignItems = Align.Center;
        playerCard.style.paddingLeft = 17f;
        playerCard.style.paddingRight = 16f;
        playerCard.style.paddingTop = 12f;
        playerCard.style.paddingBottom = 12f;
        playerCard.style.minHeight = 112f;
        playerCard.style.backgroundColor = new StyleColor(up ? new Color(.14f, .24f, .30f, 1f) : new Color(.25f, .20f, .23f, 1f));
        report.Add(playerCard);
        var identity = new VisualElement();
        identity.style.flexGrow = 1f;
        identity.style.minWidth = 0f;
        string direction = up ? "↑ 上调 +" : "↓ 下调 ";
        var change = LText(direction + delta, 13, true);
        change.style.color = new StyleColor(accent);
        identity.Add(change);
        var playerName = LText(name, 27, true);
        playerName.style.whiteSpace = WhiteSpace.Normal;
        identity.Add(playerName);
        string metadata = club;
        if (!string.IsNullOrWhiteSpace(row[4])) metadata += "  ·  " + AgeText(row[4]);
        if (!string.IsNullOrWhiteSpace(row[5])) metadata += "  ·  " + row[5];
        var clubLabel = LText(metadata, 12, false);
        clubLabel.style.whiteSpace = WhiteSpace.Normal;
        identity.Add(clubLabel);
        playerCard.Add(identity);
        var face = FaceBox(null, NameInitials(name), 94f);
        face.style.marginLeft = 14f;
        face.style.flexShrink = 0f;
        if (!preview && !string.IsNullOrEmpty(uid)) QueuePlayerFace(face, uid);
        playerCard.Add(face);

        var findings = new VisualElement();
        findings.style.paddingTop = 15f;
        findings.style.paddingLeft = 17f;
        findings.style.paddingRight = 17f;
        findings.style.paddingBottom = 13f;
        report.Add(findings);
        if (!preview && row[14] == "3")
        {
            var story = new VisualElement();
            story.style.backgroundColor = new StyleColor(new Color(.14f, .19f, .25f, 1f));
            story.style.borderLeftWidth = 3f;
            story.style.borderLeftColor = new StyleColor(new Color(.77f, .64f, .45f, 1f));
            story.style.paddingLeft = 11f;
            story.style.paddingRight = 10f;
            story.style.paddingTop = 8f;
            story.style.paddingBottom = 8f;
            story.Add(LText("球探故事  ·  " + tag, 13, true));
            AddMailPara(story, "这封历史报告保留了当时的判断。逐场动作、对手和职责需结合原生比赛记录复核。", 4f);
            findings.Add(story);
        }

        var evidence = new VisualElement();
        evidence.style.flexDirection = FlexDirection.Row;
        evidence.style.flexWrap = Wrap.Wrap;
        evidence.style.marginTop = 8f;
        findings.Add(evidence);
        AddMailEvidence(evidence, "有效样本", string.IsNullOrWhiteSpace(row[12]) ? "待记录" : row[12] + " 场");
        AddMailEvidence(evidence, "上场分钟", string.IsNullOrWhiteSpace(row[13]) ? "待记录" : row[13] + " 分钟");
        AddMailEvidence(evidence, "比赛环境", preview ? "待记录" : comp);

        var full = new VisualElement();
        full.style.display = DisplayStyle.None;
        full.style.marginTop = 4f;
        findings.Add(LBtn("查看完整依据", () => full.style.display = full.resolvedStyle.display == DisplayStyle.None
            ? DisplayStyle.Flex : DisplayStyle.None, "ghost"));
        findings.Add(full);
        if (preview)
            AddMailPara(full, "正式邮件在此显示已归档的比赛统计和潜力判断依据。", 5f);
        else
        {
            List<string> narrative = BuildMailNarrative(row, name, club, comp, delta);
            for (int index = 1; index < narrative.Count; index++) AddMailPara(full, narrative[index], 5f);
            if (DynamicPaConfig.ShowExactReportPa.Value) AddMailPara(full, "潜力上限  " + row[6] + " → " + row[7], 5f);
        }
    }

    static void AddMailEvidence(VisualElement row, string label, string value)
    {
        var tile = new VisualElement();
        tile.style.flexGrow = 1f;
        tile.style.minWidth = 107f;
        tile.style.marginRight = 10f;
        tile.style.marginTop = 7f;
        tile.style.marginBottom = 10f;
        tile.style.paddingTop = 8f;
        tile.style.borderTopWidth = 1f;
        tile.style.borderTopColor = new StyleColor(new Color(.28f, .34f, .40f, 1f));
        var title = LText(label, 11, false);
        title.style.color = new StyleColor(new Color(.68f, .76f, .84f, 1f));
        tile.Add(title);
        var detail = LText(value, 15, true);
        detail.style.whiteSpace = WhiteSpace.Normal;
        tile.Add(detail);
        row.Add(tile);
    }


    static List<string[]> LoadScoutRows()
    {
        var rows = new List<string[]>();
        if (!_saveReady || !_scoutCareerVisible || !TryReadDate(out DateTime currentDay)) return rows;
        long module = ModuleBase();
        if (module == 0 || ReadU64(module + GameUi) != _lastGameUi
            || ReadU64(module + PlayerArrayPair) != _lastArrayBegin || ReadLoadCount() != _lastLoadCount)
            return rows;

        DateTime.TryParseExact(_baselineGameDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out DateTime baseline);
        try
        {
            rows = PaMailArchive.ReadRows(OutboxDirForSave(), Math.Max(60, DynamicPaConfig.ScoutReadLimit.Value),
                baseline, currentDay);
        }
        catch (IOException ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA MAIL: 读取失败：" + ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA MAIL: 无权读取：" + ex.Message);
        }
        ResolveMissingScoutNames(rows);
        return rows;
    }

    // 旧记录里写死的「球员#uid」在显示时按 uid 回查一次实时内存，避免重跑评估才能看到名字
    static readonly Dictionary<uint, string> NameByUidCache = new Dictionary<uint, string>();
    static void ResolveMissingScoutNames(List<string[]> rows)
    {
        try
        {
            var want = new HashSet<uint>();
            for (int i = 0; i < rows.Count; i++)
            {
                string[] r = rows[i];
                if (r == null || r.Length < 11) continue;
                uint u = ParseU(r[10]);
                if (u == 0) continue;
                string cached;
                if (NameByUidCache.TryGetValue(u, out cached) && !string.IsNullOrEmpty(cached))
                {
                    if (string.IsNullOrEmpty(r[1]) || r[1].StartsWith("球员#", StringComparison.Ordinal))
                        r[1] = cached;
                    continue;
                }
                if (string.IsNullOrEmpty(r[1]) || r[1].StartsWith("球员#", StringComparison.Ordinal))
                    want.Add(u);
            }
            if (want.Count == 0) return;

            long module = ModuleBase();
            if (module == 0) return;
            ulong begin = ReadU64(module + PlayerArrayPair);
            ulong end = ReadU64(module + PlayerArrayPair + 8);
            if (begin == 0 || end <= begin || (end - begin) % 8 != 0) return;
            ulong count = (end - begin) / 8;
            if (count > 200000) return;

            var found = new Dictionary<uint, string>();
            for (ulong i = 0; i < count; i++)
            {
                ulong p = ReadU64((long)begin + (long)i * 8);
                if (p == 0) continue;
                uint uid = ReadU32((long)p + PlayerUid);
                if (uid == 0 || !want.Contains(uid)) continue;
                PlayerRow tmp = new PlayerRow();
                tmp.Address = p;
                tmp.Uid = uid;
                string nm = LazyName(ref tmp);
                if (!string.IsNullOrEmpty(nm) && !nm.StartsWith("球员#", StringComparison.Ordinal))
                {
                    found[uid] = nm;
                    if (found.Count >= want.Count) break;
                }
            }
            foreach (KeyValuePair<uint, string> kv in found) NameByUidCache[kv.Key] = kv.Value;
            if (found.Count == 0) return;

            for (int i = 0; i < rows.Count; i++)
            {
                string[] r = rows[i];
                if (r == null || r.Length < 11) continue;
                string nm;
                if (!found.TryGetValue(ParseU(r[10]), out nm) || string.IsNullOrEmpty(nm)) continue;
                if (string.IsNullOrEmpty(r[1]) || r[1].StartsWith("球员#", StringComparison.Ordinal))
                    r[1] = nm;
                else if (HasCjk(nm) && !HasCjk(r[1]))
                    r[1] = nm;
            }
        }
        catch { }
    }

    static void DumpTreeDeep(VisualElement root, string prefix, int maxDepth, ref string sig, ref int count)
    {
        var sb = new StringBuilder();
        WalkTree(root, 0, maxDepth, sb);
        if (sb.Length == 0) return;
        string h = FnvHash(sb.ToString());
        if (h == sig) return;
        sig = h;
        if (count >= 12) return;
        count++;
        try
        {
            string pdir = DynamicPaConfig.ProbeDir.Value;
            Directory.CreateDirectory(pdir);
            string file = Path.Combine(pdir, prefix + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
            File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            DynamicPaPlugin.Sink.LogInfo("DYNAMIC PA UI: 导航树已转储 " + file);
        }
        catch { }
    }

    static string FnvHash(string s)
    {
        uint h = 2166136261u;
        foreach (char ch in s)
        {
            h ^= ch;
            h *= 16777619u;
        }
        return h.ToString("X", CultureInfo.InvariantCulture);
    }

    static void AppendProbe(string name, string line)
    {
        try
        {
            string pdir = DynamicPaConfig.ProbeDir.Value;
            Directory.CreateDirectory(pdir);
            File.AppendAllText(Path.Combine(pdir, name), line + "\n", Encoding.UTF8);
        }
        catch { }
    }

    static string JsonField(string json, string key)
    {
        string pat = "\"" + key + "\":";
        int i = json.IndexOf(pat, StringComparison.Ordinal);
        if (i < 0) return null;
        i += pat.Length;
        while (i < json.Length && json[i] == ' ') i++;
        if (i < json.Length && json[i] == '"')
        {
            int j = json.IndexOf('"', i + 1);
            return j > i ? json.Substring(i + 1, j - i - 1) : null;
        }
        int k = i;
        while (k < json.Length && (char.IsDigit(json[k]) || json[k] == '-' || json[k] == '.')) k++;
        return json.Substring(i, k - i);
    }

    static string FormatOutboxLine(string json)
    {
        try
        {
            if (json == null || json.Length < 10 || json[0] != '{') return null;
            string date = JsonField(json, "date") ?? "";
            string name = JsonField(json, "name") ?? "?";
            string club = JsonField(json, "club") ?? "?";
            string fromS = JsonField(json, "pa_from") ?? "";
            string toS = JsonField(json, "pa_to") ?? "";
            string tag = JsonField(json, "tag") ?? "";
            int a, b;
            char arrow = '=';
            if (int.TryParse(fromS, out a) && int.TryParse(toS, out b))
                arrow = b > a ? '↑' : (b < a ? '↓' : '=');
            string d = date.Length >= 5 ? date.Substring(5) : date;
            return d + "  " + arrow + "  " + name + "（" + club + "）  PA " + fromS + "→" + toS + "  " + tag;
        }
        catch { return null; }
    }

    static List<string> ReadOutboxFormatted(int max)
    {
        var res = new List<string>();
        try
        {
            string odir = OutboxDirForSave();
            if (!Directory.Exists(odir)) return res;
            string[] files = Directory.GetFiles(odir, "*.jsonl");
            Array.Sort(files, StringComparer.Ordinal);
            for (int fi = files.Length - 1; fi >= 0 && res.Count < max; fi--)
            {
                string[] lines = File.ReadAllLines(files[fi], Encoding.UTF8);
                for (int i = lines.Length - 1; i >= 0 && res.Count < max; i--)
                {
                    string fmt = FormatOutboxLine(lines[i]);
                    if (fmt != null) res.Add(fmt);
                }
            }
        }
        catch { }
        return res;
    }

    // ============ 快照（P| 旧格式兼容 + X| 扩展状态） ============

    [HideFromIl2Cpp]
    static void LoadSnapshot()
    {
        _snapshots.Clear();
        _snapshotScope = -1;
        _saveId = null;
        _saveIdBase = null;
        _saveEpoch = null;
        _baselineGameDate = null;
        if (!File.Exists(_snapshotPath)) return;
        try
        {
            foreach (string line in File.ReadAllLines(_snapshotPath, Encoding.UTF8))
            {
                if (line.StartsWith("S|", StringComparison.Ordinal))
                {
                    string[] h = line.Split('|');
                    int s;
                    if (h.Length >= 2 && int.TryParse(h[1], out s)) _snapshotScope = s;
                }
                else if (line.StartsWith("V|", StringComparison.Ordinal))
                {
                    string[] h = line.Split('|');
                    if (h.Length >= 2 && !string.IsNullOrEmpty(h[1]))
                    {
                        _saveId = h[1];
                        int tilde = _saveId.IndexOf('~');
                        if (tilde > 0)
                        {
                            _saveIdBase = _saveId.Substring(0, tilde);
                            _saveEpoch = _saveId.Substring(tilde + 1);
                        }
                        else
                        {
                            _saveIdBase = _saveId;
                            _saveEpoch = "";
                        }
                    }
                }
                else if (line.StartsWith("M|", StringComparison.Ordinal))
                {
                    string[] h = line.Split('|');
                    if (h.Length >= 3) ulong.TryParse(h[2], out _lastLoadCount);
                }
                else if (line.StartsWith("T|", StringComparison.Ordinal))
                {
                    string[] h = line.Split('|');
                    long ticks;
                    if (h.Length >= 2 && long.TryParse(h[1], out ticks) && ticks > 0)
                        _baselineSavedAt = new DateTime(ticks);
                }
                else if (line.StartsWith("B|", StringComparison.Ordinal))
                {
                    string[] h = line.Split('|');
                    if (h.Length >= 2) _baselineMonth = h[1];
                }
                else if (line.StartsWith("D|", StringComparison.Ordinal))
                {
                    string[] h = line.Split('|');
                    if (h.Length >= 2 && h[1].Length >= 10) _baselineGameDate = h[1];
                }
                else if (line.StartsWith("F|", StringComparison.Ordinal))
                {
                    string[] h = line.Split('|');
                    if (h.Length >= 2 && h[1].Length > 0) _saveFileKey = h[1] + "|" + (h.Length >= 3 ? h[2] : "");
                }
                else if (line.StartsWith("P|", StringComparison.Ordinal))
                {
                    string[] f = line.Split('|');
                    if (f.Length < 8) continue;
                    Snapshot s = new Snapshot();
                    s.Uid = ParseU(f[1]);
                    s.Minutes = (int)ParseU(f[2]);
                    s.RatingSum = (int)ParseU(f[3]);
                    s.Rated = (int)ParseU(f[4]);
                    s.Pa = (int)ParseU(f[5]);
                    s.SeasonGain = (int)ParseU(f[6]);
                    s.SeasonLoss = (int)ParseU(f[7]);
                    s.SeasonKey = f.Length >= 9 ? (int)ParseU(f[8]) : 0;
                    s.LastWriteDate = f.Length >= 10 ? (f[9] ?? "") : "";
                    s.StatsDay = f.Length >= 11 ? (int)ParseU(f[10]) : 0;
                    _snapshots[s.Uid] = s;
                }
                else if (line.StartsWith("X|", StringComparison.Ordinal))
                {
                    string[] f = line.Split('|');
                    if (f.Length < 27) continue;
                    Snapshot s;
                    uint uid = ParseU(f[1]);
                    if (!_snapshots.TryGetValue(uid, out s)) { s = new Snapshot { Uid = uid }; _snapshots[uid] = s; }
                    double d;
                    s.Balance = double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
                    s.CareerGain = (int)ParseU(f[3]);
                    s.PrevCompUid = ParseU(f[4]);
                    s.PrevDivLevel = (int)ParseU(f[5]);
                    s.MonthsInPrevComp = (int)ParseU(f[6]);
                    s.MonthsInComp = (int)ParseU(f[7]);
                    s.DecCount = (int)ParseU(f[8]);
                    s.NegStreak = (int)ParseU(f[9]);
                    s.NegRatedAcc = (int)ParseU(f[10]);
                    s.LockUntil = f[11] ?? "";
                    s.BoostUntil = f[12] ?? "";
                    s.BoostFloor = double.TryParse(f[13], NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
                    s.LastWriteDate = f[14] ?? "";
                    s.StorySeason = (int)ParseU(f[15]);
                    s.StoryMask = (int)ParseU(f[16]);
                    s.InjSigField = long.TryParse(f[17], NumberStyles.Integer, CultureInfo.InvariantCulture, out long lv) ? lv : 0;
                    s.InjWasLong = f[18] == "1";
                    s.ComebackEnd = f[19] ?? "";
                    s.EvolveState = (int)ParseU(f[20]);
                    s.EvolveShift = double.TryParse(f[21], NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
                    s.CurCompUid = ParseU(f[22]);
                    s.CurDivLevel = (int)ParseU(f[23]);
                    s.InjLongestField = (int)ParseU(f[24]);
                    int dirVal;
                    s.ArrowDir = int.TryParse(f[25], NumberStyles.Integer, CultureInfo.InvariantCulture, out dirVal) ? dirVal : 0;
                    s.ArrowDate = f[26] ?? "";
                }
            }
        }
        catch (Exception ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 读取基准失败，重建：" + ex.Message);
            _snapshots.Clear();
            _snapshotScope = -1;
        }
    }

    [HideFromIl2Cpp]
    static bool SaveSnapshot(string monthKey)
    {
        try
        {
            var all = new List<string>();
            all.Add("# FM27 Dynamic PA snapshot v4 (engine v2.3)");
            all.Add("S|" + _snapshotScope.ToString(CultureInfo.InvariantCulture));
            all.Add("V|" + (_saveId ?? ""));
            all.Add("M|" + monthKey + "|" + _lastLoadCount.ToString(CultureInfo.InvariantCulture));
            all.Add("T|" + DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture));
            all.Add("B|" + (_baselineMonth ?? monthKey));
            all.Add("D|" + (_baselineGameDate ?? ""));
            string fk = _saveFileKey ?? "";
            int fsep = fk.LastIndexOf('|');
            all.Add("F|" + (fsep > 0 ? fk.Substring(0, fsep) : fk) + "|" + (fsep > 0 ? fk.Substring(fsep + 1) : ""));
            lock (Gate)
            {
                foreach (var s in _snapshots.Values)
                {
                    all.Add("P|" + s.Uid.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.Minutes.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.RatingSum.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.Rated.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.Pa.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.SeasonGain.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.SeasonLoss.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.SeasonKey.ToString(CultureInfo.InvariantCulture)
                        + "|" + (s.LastWriteDate ?? "")
                        + "|" + s.StatsDay.ToString(CultureInfo.InvariantCulture));
                    all.Add("X|" + s.Uid.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.Balance.ToString("0.00", CultureInfo.InvariantCulture)
                        + "|" + s.CareerGain.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.PrevCompUid.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.PrevDivLevel.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.MonthsInPrevComp.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.MonthsInComp.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.DecCount.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.NegStreak.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.NegRatedAcc.ToString(CultureInfo.InvariantCulture)
                        + "|" + (s.LockUntil ?? "")
                        + "|" + (s.BoostUntil ?? "")
                        + "|" + s.BoostFloor.ToString("0.00", CultureInfo.InvariantCulture)
                        + "|" + (s.LastWriteDate ?? "")
                        + "|" + s.StorySeason.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.StoryMask.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.InjSigField.ToString(CultureInfo.InvariantCulture)
                        + "|" + (s.InjWasLong ? "1" : "0")
                        + "|" + (s.ComebackEnd ?? "")
                        + "|" + s.EvolveState.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.EvolveShift.ToString("0.00", CultureInfo.InvariantCulture)
                        + "|" + s.CurCompUid.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.CurDivLevel.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.InjLongestField.ToString(CultureInfo.InvariantCulture)
                        + "|" + s.ArrowDir.ToString(CultureInfo.InvariantCulture)
                        + "|" + (s.ArrowDate ?? ""));
                }
            }

            PaSnapshotFile.Publish(_snapshotPath, all);
            _baselineSavedAt = DateTime.Now;
            return true;
        }
        catch (Exception ex)
        {
            DynamicPaPlugin.Sink.LogWarning("DYNAMIC PA: 保存基准失败：" + ex.Message);
            return false;
        }
    }

    static uint ParseU(string s)
    {
        uint v;
        return uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0u;
    }

    static string AgeText(string s)
    {
        int a;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out a) && a > 0 ? a + "岁" : "年龄未收录";
    }

    static string LazyName(ref PlayerRow r)
    {
        if (r.NameCache == null)
        {
            string s = ReadNameAt((long)r.Address);
            if (LooksBroken(s)) s = ReadNameAt((long)r.Address + PersonShift); // 球员兼教练：person 块后移 0xF8
            if (LooksBroken(s))
            {
                NameProbe(ref r, ReadU64((long)r.Address + PlayerFullName));
                s = "球员#" + r.Uid;
            }
            r.NameCache = s ?? "?";
        }
        return r.NameCache;
    }

    // 与游戏显示顺序一致：常用名 > 全名 > 名+姓（name-table 条目本身已是当前语言的本地化文本）
    static string ReadNameAt(long a)
    {
        string s = ReadNameEntry(ReadU64(a + PlayerCommonName));
        ulong fullPtr = ReadU64(a + PlayerFullName);
        if (LooksBroken(s)) s = ReadFMString(fullPtr);
        if (LooksBroken(s)) s = ReadFMStringU16(fullPtr);
        if (LooksBroken(s))
        {
            string f = ReadNameEntry(ReadU64(a + PlayerFirstName));
            string l = ReadNameEntry(ReadU64(a + PlayerLastName));
            s = JoinPersonName(f, l);
        }
        return s;
    }

    // name-table 条目：entry+0 指向 FM 字符串，entry+8 起是 id/nation/weight
    static string ReadNameEntry(ulong entry)
    {
        if (entry == 0) return null;
        string t = ReadFMString(ReadU64((long)entry));
        if (LooksBroken(t)) t = ReadFMStringU16(ReadU64((long)entry));
        return LooksBroken(t) ? null : t;
    }

    // 中文名「姓+名」不带空格，西文名「名 姓」
    static string JoinPersonName(string first, string last)
    {
        if (string.IsNullOrEmpty(first)) return string.IsNullOrEmpty(last) ? null : last;
        if (string.IsNullOrEmpty(last)) return first;
        if (HasCjk(first) || HasCjk(last)) return last + first;
        return first + " " + last;
    }

    static bool HasCjk(string s)
    {
        foreach (char c in s)
            if ((c >= 0x3400 && c <= 0x4DBF) || (c >= 0x4E00 && c <= 0x9FFF)) return true;
        return false;
    }

    // 空串/乱码/控制符判定
    static bool LooksBroken(string s)
    {
        if (string.IsNullOrEmpty(s)) return true;
        int bad = 0;
        foreach (char c in s) if (c == '\0' || c == '\ufffd' || c < 0x20) bad++;
        return bad * 2 > s.Length;
    }

    // UTF-16 版 FM 字符串读取（韩文等 UTF-8 解不开的名字兜底）
    static string ReadFMStringU16(ulong ptr)
    {
        if (ptr == 0) return null;
        byte[] len = new byte[4];
        if (!ReadBytes((long)ptr, len, 4)) return null;
        int n = BitConverter.ToInt32(len, 0);
        if (n <= 0 || n > 2048 || (n % 2) != 0) return null;
        byte[] bytes = new byte[n];
        if (!ReadBytes((long)ptr + 4, bytes, n)) return null;
        try { string s = Encoding.Unicode.GetString(bytes).Trim('\0').Trim(); return s.Length > 0 ? s : null; }
        catch { return null; }
    }

    // 名字读取失败探针：采原始字节供下次校准（含汉化名偏差排查）
    static int _nameProbeLines;
    static void NameProbe(ref PlayerRow r, ulong ptr)
    {
        if (_nameProbeLines >= 200) return;
        _nameProbeLines++;
        try
        {
            byte[] head = new byte[48];
            ReadBytes((long)ptr, head, head.Length);
            byte[] alt = new byte[16];
            ReadBytes((long)r.Address + PlayerFullName - 8, alt, alt.Length);
            AppendProbe("name-" + DateTime.Now.ToString("yyyyMMdd") + ".log",
                "uid=" + r.Uid + " ptr=" + ptr.ToString("X") + " head=" + BitConverter.ToString(head) + " off-8=" + BitConverter.ToString(alt));
        }
        catch { }
    }

    static string LazyClub(ref PlayerRow r)
    {
        if (r.ClubNameCache == null)
            r.ClubNameCache = ReadFMString(ReadU64((long)r.ClubPtr + ClubName)) ?? "?";
        return r.ClubNameCache;
    }

    static string ReadFMString(ulong ptr)
    {
        if (ptr == 0) return null;
        byte[] len = new byte[4];
        if (!ReadBytes((long)ptr, len, 4)) return null;
        int n = BitConverter.ToInt32(len, 0);
        if (n <= 0 || n > 1024) return null;
        byte[] bytes = new byte[n];
        if (!ReadBytes((long)ptr + 4, bytes, n)) return null;
        try { return Encoding.UTF8.GetString(bytes).Trim(); }
        catch { return null; }
    }

    static bool ReadBytes(long address, byte[] buffer, int count)
    {
        if (address <= 0x10000 || buffer == null || count <= 0 || count > buffer.Length) return false;
        IntPtr read;
        return ReadProcessMemory(Self, (IntPtr)address, buffer, (IntPtr)count, out read) && read.ToInt64() == count;
    }

    static byte ReadU8(long address) { byte[] b = new byte[1]; return ReadBytes(address, b, 1) ? b[0] : (byte)0; }
    static ushort ReadU16(long address) { byte[] b = new byte[2]; return ReadBytes(address, b, 2) ? BitConverter.ToUInt16(b, 0) : (ushort)0; }
    static uint ReadU32(long address) { byte[] b = new byte[4]; return ReadBytes(address, b, 4) ? BitConverter.ToUInt32(b, 0) : 0u; }
    static ulong ReadU64(long address) { byte[] b = new byte[8]; return ReadBytes(address, b, 8) ? BitConverter.ToUInt64(b, 0) : 0ul; }
    static int ReadI32(long address) { byte[] b = new byte[4]; return ReadBytes(address, b, 4) ? BitConverter.ToInt32(b, 0) : 0; }

    struct PlayerRow
    {
        public ulong Address;
        public uint Uid;
        public int Ca;
        public int Pa;
        public int TeamKind;
        public ulong TeamPtr;
        public ulong ClubPtr;
        public ulong CompPtr;
        public uint ClubUid;
        public uint CompetitionUid;
        public int DivLevel;
        public int DobYear;
        public int DobMonth;
        public int DobDay;
        public int Minutes;
        public int RatingSum;
        public int Rated;
        public bool StatsRead;
        public int BestPosIdx;
        public int BestPosRating;
        public double StyleP;
        public double StyleT;
        public double StyleShift;
        public bool InjActive;
        public long InjSig;
        public int InjLongest;
        public string InjKindName;
        public string InjStarted;
        public int InjStride;
        public string NameCache;
        public string ClubNameCache;
    }

    struct Snapshot
    {
        public Snapshot() { }
        public uint Uid;
        public int Minutes;
        public int RatingSum;
        public int Rated;
        public int StatsDay;
        public int Pa;
        public int SeasonGain;
        public int SeasonLoss;
        public int SeasonKey;
        public double Balance;
        public int CareerGain;
        public uint PrevCompUid;
        public int PrevDivLevel;
        public int MonthsInPrevComp;
        public int MonthsInComp;
        public uint CurCompUid;
        public int CurDivLevel;
        public int InjLongestField;
        public int ArrowDir;
        public string ArrowDate = "";
        public int DecCount;
        public int NegStreak;
        public int NegRatedAcc;
        public string LockUntil = "";
        public string BoostUntil = "";
        public double BoostFloor;
        public string LastWriteDate = "";
        public int StorySeason;
        public int StoryMask;
        public long InjSigField;
        public bool InjWasLong;
        public string ComebackEnd = "";
        public int EvolveState;
        public double EvolveShift;
    }

    static readonly Dictionary<uint, Snapshot> _snapshots = new Dictionary<uint, Snapshot>();
}

