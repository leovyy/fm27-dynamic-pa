using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rule = PaStoryRules;

internal static class StoryChecks
{
    static readonly DateTime Stage = new DateTime(2027, 1, 1);
    static readonly DateTime Today = Stage.AddDays(200);
    static readonly Rule.Protection Eligible = new(22, false, false, false, true, 0, default);

    internal static void Run(string directory, Action<bool, string> check)
    {
        var expected = new[] { 2, 1, 2, -1, 1, 0, 1, 1, 1, 1, 1, 1 };
        foreach (Rule.Kind kind in Enum.GetValues<Rule.Kind>())
        {
            var episode = Episode(kind);
            var result = Rule.Decide(episode, Today, Stage.AddDays(-200), Eligible);
            check(result?.Step == expected[(int)kind], "故事门槛 " + kind);
            check(result?.FirstMatch == episode.FollowUp[0].Id && result?.LastMatch == episode.FollowUp[^1].Id,
                "故事保留代表比赛 " + kind);
        }

        var level = Episode(Rule.Kind.AdultLevel);
        check(Rule.Decide(level, Today, Stage.AddDays(-200), Eligible with { Locked = true }) == null, "故事保留既有双向锁");
        check(Rule.Decide(level, Today, Stage.AddDays(-200), Eligible with { CoolingDown = true }) == null, "故事保留冷却期");
        check(Rule.Decide(level, Today, Stage.AddDays(-200), Eligible with { LatestException = Today.AddDays(-179) }) == null,
            "跨赛季仍检查滚动 180 日");
        check(Rule.Decide(level, Today, Stage.AddDays(-200), Eligible with { UsedThisSeason = 1 }) == null, "同类赛季额度不能重置");
        check(Rule.Decide(level, Today, Stage, Eligible) == null, "当前档基点前故事不参加评估");
        check(Rule.Decide(Episode(Rule.Kind.SustainedDecline), Today, Stage.AddDays(-200), Eligible with { Age = 17 }) == null,
            "未成年人禁止故事下调");
        check(Rule.Decide(Episode(Rule.Kind.AcademyToSenior), Today, Stage.AddDays(-200), Eligible with { Age = 17 })?.Step == 1,
            "青年满足更严格证据时最多上调一点");
        check(Rule.Decide(Episode(Rule.Kind.BeyondInjuryBaseline), Today, Stage.AddDays(-200), Eligible with { InjuryProtection = true }) == null,
            "长伤保护期间不走例外");
        check(Rule.Decide(Episode(Rule.Kind.SustainedDecline, missingMedical: true), Today, Stage.AddDays(-200), Eligible) == null,
            "无法排除伤病时不下调");
        check(Rule.Decide(Episode(Rule.Kind.BeyondInjuryBaseline, sameBaseline: true), Today, Stage.AddDays(-200), Eligible) == null,
            "只恢复伤前水平不加潜力");
        check(Rule.Decide(Episode(Rule.Kind.AdultLevel, duplicates: true), Today, Stage.AddDays(-200), Eligible) == null,
            "重复比赛 ID 无法增加样本");
        check(Rule.Decide(Episode(Rule.Kind.AdultLevel, weakPeerRetest: true), Today, Stage.AddDays(-200), Eligible) == null,
            "移除参考组最大来源后不再达标则淘汰");
        check(Rule.Decide(Episode(Rule.Kind.AdultLevel, oneGame: true), Today, Stage.AddDays(-200), Eligible) == null,
            "单场极端表现不触发");
        check(Rule.Decide(Episode(Rule.Kind.AdultLevel, oneTestSource: true), Today, Stage.AddDays(-200), Eligible) == null,
            "缺少独立技能复测则淘汰");
        check(Rule.Decide(Episode(Rule.Kind.AdultLevel, futureMatch: true), Today, Stage.AddDays(-200), Eligible) == null,
            "禁止读取未来比赛");
        check(Rule.CompareWithRegular(1, 2) == 2 && Rule.CompareWithRegular(2, 1) == 2,
            "故事路径与常规同向取较强档位");
        check(Rule.CompareWithRegular(1, -1) == 0, "常规与故事方向冲突时保持观察");

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.Converters.Add(new JsonStringEnumConverter());
        const string career = "saved-TEST-COPY";
        string input = Path.Combine(directory, PaStoryEvidenceFile.FileName);
        var episodes = new[] { level, level, Episode(Rule.Kind.Goalkeeper) };
        File.WriteAllText(input, JsonSerializer.Serialize(new PaStoryEvidenceFile.Packet
        {
            Schema = "fm27-pa-story-evidence/1", Career = career, RecordedAsOf = Today, Episodes = episodes
        }, options));
        Dictionary<uint, Rule.Episode[]> read = PaStoryEvidenceFile.Read(directory, career, Today);
        check(read[99].Length == 1 && read[99][0].Kind == Rule.Kind.Goalkeeper, "重复球员故事类型不按文件顺序择一");
        bool blocked = false;
        try { PaStoryEvidenceFile.Read(directory, "saved-OTHER-COPY", Today); }
        catch (InvalidDataException) { blocked = true; }
        check(blocked, "另一个存档不能导入相同证据包");
        blocked = false;
        try { PaStoryEvidenceFile.Read(directory, career, Today.AddDays(-1)); }
        catch (InvalidDataException) { blocked = true; }
        check(blocked, "回档后不能导入未来证据包");
    }

    static Rule.Episode Episode(Rule.Kind kind, bool duplicates = false, bool weakPeerRetest = false, bool oneGame = false,
        bool oneTestSource = false, bool futureMatch = false, bool sameBaseline = false, bool missingMedical = false)
    {
        bool down = kind == Rule.Kind.SustainedDecline;
        bool goalkeeper = kind == Rule.Kind.Goalkeeper;
        bool roleChange = kind == Rule.Kind.RoleChange;
        var first = goalkeeper ? Rule.Duty.SaveShots : Rule.Duty.ProgressBall;
        var second = goalkeeper ? Rule.Duty.Distribute : Rule.Duty.DefendSpace;

        Rule.Fixture Match(int i, bool past)
        {
            double score = past ? (sameBaseline ? 92 : down ? 50 : 51) : down ? 16 : 93;
            int id = !past && duplicates && i == 1 ? 0 : i;
            return new Rule.Fixture
            {
                Id = (uint)(id + (past ? 2 : 1000)), Day = Stage.AddDays(past ? -112 + i * 6 : futureMatch && i == 27 ? 230 : i * 7),
                Competition = (uint)(past ? 30 : 31), Opponent = (uint)(900 + i % 7), Team = (uint)(past ? 120 : 121),
                Origin = Rule.Source.MatchReport, Senior = !past || kind != Rule.Kind.AcademyToSenior, Competitive = true,
                Level = past && kind == Rule.Kind.AdultLevel ? 4 : 2, Minutes = 90, Started = true, System = (uint)(11 + i % 2),
                Environment = (uint)(21 + i % 2), HighPressurePhase = i % 3 == 0, Role = past && roleChange ? "边路终结" : goalkeeper ? "门将" : "推进与协防",
                First = Measure(past && roleChange ? Rule.Duty.Finish : first, "match-primary-" + i, score),
                Second = Measure(second, "match-secondary-" + i, score)
            };
        }

        Rule.Metric Measure(Rule.Duty duty, string id, double score) => new()
        {
            Duty = duty, EvidenceId = id, Opportunities = 9, ReferenceSize = 37, ReferenceSizeWithoutLargestSource = 26,
            Percentile = score, PercentileWithoutLargestSource = weakPeerRetest ? 49 : score - 1
        };

        var tests = new List<Rule.AbilityTest>();
        foreach (Rule.Duty duty in new[] { first, second })
        {
            tests.Add(new Rule.AbilityTest { Duty = duty, Day = Stage.AddDays(5), SessionId = 1,
                Origin = Rule.Source.TrainingAssessment, ChangePercentile = down ? 14 : 91 });
            tests.Add(new Rule.AbilityTest { Duty = duty, Day = Stage.AddDays(36), SessionId = 2,
                Origin = oneTestSource ? Rule.Source.TrainingAssessment : Rule.Source.SkillRetest, ChangePercentile = down ? 15 : 89 });
        }
        return new Rule.Episode
        {
            Kind = kind, Player = 99, EventDay = Stage, SourceRecord = "native-test-fixture",
            EventSource = kind switch
            {
                Rule.Kind.AdultLevel or Rule.Kind.AcademyToSenior or Rule.Kind.LoanReturn => Rule.Source.RegistrationHistory,
                Rule.Kind.BeyondInjuryBaseline => Rule.Source.MedicalHistory,
                Rule.Kind.TrainingTransfer => Rule.Source.TrainingAssessment,
                Rule.Kind.RoleChange or Rule.Kind.CrossSystem => Rule.Source.TacticalAnalysis,
                Rule.Kind.LaterDevelopment => Rule.Source.SkillRetest,
                _ => Rule.Source.MatchReport
            },
            FirstAvailableAfterInjury = Stage, LastInjury = down ? default : Stage.AddDays(-50),
            MedicalHistoryFrom = missingMedical ? default : Stage.AddDays(-100), MedicalHistoryThrough = Today,
            RoleStableSince = Stage.AddDays(-45), HomeClubTeam = 121, LoanTeam = 120,
            Baseline = Enumerable.Range(0, 5).Select(i => Match(i, true)).ToArray(),
            FollowUp = Enumerable.Range(0, oneGame ? 1 : 28).Select(i => Match(i, false)).ToArray(), Abilities = tests.ToArray()
        };
    }
}
