using System;
using System.Collections.Generic;
using System.Linq;

internal static class PaStoryRules
{
    internal enum Kind
    {
        AdultLevel, LaterDevelopment, SustainedBreakthrough, SustainedDecline,
        BeyondInjuryBaseline, TrainingTransfer, HighPressure, RoleChange,
        AcademyToSenior, LoanReturn, Goalkeeper, CrossSystem
    }

    internal enum Duty { Unknown, ProgressBall, CreateChances, Finish, DefendSpace, WinBall, SaveShots, ClaimArea, Distribute }
    internal enum Source { Unknown, MatchReport, TacticalAnalysis, TrainingAssessment, SkillRetest, MedicalHistory, RegistrationHistory }

    internal sealed class Fixture
    {
        public uint Id { get; init; }
        public DateTime Day { get; init; }
        public uint Competition { get; init; }
        public uint Opponent { get; init; }
        public uint Team { get; init; }
        public int Minutes { get; init; }
        public int Level { get; init; }
        public bool Senior { get; init; }
        public bool Competitive { get; init; }
        public bool Started { get; init; }
        public bool HighPressurePhase { get; init; }
        public uint System { get; init; }
        public uint Environment { get; init; }
        public string Role { get; init; }
        public Source Origin { get; init; }
        public Metric First { get; init; }
        public Metric Second { get; init; }
    }

    internal sealed class Metric
    {
        public Duty Duty { get; init; }
        public string EvidenceId { get; init; }
        public int Opportunities { get; init; }
        public int ReferenceSize { get; init; }
        public int ReferenceSizeWithoutLargestSource { get; init; }
        public double Percentile { get; init; }
        public double PercentileWithoutLargestSource { get; init; }
    }

    internal sealed class AbilityTest
    {
        public Duty Duty { get; init; }
        public DateTime Day { get; init; }
        public uint SessionId { get; init; }
        public Source Origin { get; init; }
        public double ChangePercentile { get; init; }
    }

    internal sealed class Episode
    {
        public Kind Kind { get; init; }
        public uint Player { get; init; }
        public DateTime EventDay { get; init; }
        public string SourceRecord { get; init; }
        public Source EventSource { get; init; }
        public uint HomeClubTeam { get; init; }
        public uint LoanTeam { get; init; }
        public DateTime FirstAvailableAfterInjury { get; init; }
        public DateTime LastInjury { get; init; }
        public DateTime MedicalHistoryFrom { get; init; }
        public DateTime MedicalHistoryThrough { get; init; }
        public DateTime RoleStableSince { get; init; }
        public Fixture[] Baseline { get; init; }
        public Fixture[] FollowUp { get; init; }
        public AbilityTest[] Abilities { get; init; }
    }

    internal readonly record struct Decision(Kind Kind, int Step, int Games, int Minutes, int Days, uint FirstMatch, uint LastMatch);
    internal readonly record struct Protection(int Age, bool Locked, bool CoolingDown, bool InjuryProtection,
        bool DecreasesEnabled, int UsedThisSeason, DateTime LatestException);

    internal static Decision? Decide(Episode episode, DateTime today, DateTime baselineDay, Protection protection)
    {
        if (episode == null || episode.Player == 0 || !Enum.IsDefined(typeof(Kind), episode.Kind)
            || episode.EventDay <= baselineDay || episode.EventDay > today || string.IsNullOrWhiteSpace(episode.SourceRecord)
            || protection.Age < 16 || protection.Locked || protection.CoolingDown || protection.InjuryProtection
            || protection.LatestException != default && (today - protection.LatestException).Days < 180
            || (protection.UsedThisSeason & (1 << (int)episode.Kind)) != 0)
            return null;

        if (episode.Kind == Kind.SustainedDecline && (!protection.DecreasesEnabled || protection.Age < 18)) return null;
        Fixture[] past = episode.Baseline ?? Array.Empty<Fixture>();
        Fixture[] matches = episode.FollowUp ?? Array.Empty<Fixture>();
        AbilityTest[] abilities = episode.Abilities ?? Array.Empty<AbilityTest>();
        if (past.Length < 2 || matches.Length < 8 || matches.Length > 120 || past.Length > 120 || abilities.Length > 64
            || past.Any(m => !Valid(m, today) || m.Day >= episode.EventDay)
            || matches.Any(m => !Valid(m, today) || m.Day < episode.EventDay)
            || past.Concat(matches).Select(m => m.Id).Distinct().Count() != past.Length + matches.Length)
            return null;

        matches = matches.OrderBy(m => m.Day).ThenBy(m => m.Id).ToArray();
        if ((today - matches[^1].Day).Days > 42) return null;
        DateTime phaseAnchor = matches[0].Day;
        int major = episode.Kind switch
        {
            Kind.AdultLevel or Kind.SustainedBreakthrough => 2,
            Kind.SustainedDecline => -1,
            Kind.TrainingTransfer => 0,
            _ => 1
        };
        int? eligible = null;
        if (major == 2 || protection.Age < 18)
        {
            if (Robust(episode, past, matches, abilities, today, phaseAnchor, 2))
                eligible = protection.Age < 18 && major != 0 ? 1 : major;
            else if (protection.Age < 18 || episode.Kind == Kind.SustainedBreakthrough) return null;
        }
        if (eligible == null && Robust(episode, past, matches, abilities, today, phaseAnchor, major == 2 ? 1 : major))
            eligible = major == 2 ? 1 : major;
        return eligible is int step ? new Decision(episode.Kind, step, matches.Length, matches.Sum(m => m.Minutes),
            (matches[^1].Day - matches[0].Day).Days, matches[0].Id, matches[^1].Id) : null;
    }

    static bool Valid(Fixture match, DateTime today) => match != null && match.Id != 0 && match.Competition != 0
        && match.Opponent != 0 && match.Team != 0 && match.Team != match.Opponent && match.Day != default && match.Day <= today
        && match.Competitive && match.Minutes is >= 20 and <= 130 && match.Level > 0 && !string.IsNullOrWhiteSpace(match.Role)
        && match.Origin is Source.MatchReport or Source.TacticalAnalysis && Valid(match.First) && Valid(match.Second)
        && match.First.Duty != match.Second.Duty && match.First.EvidenceId != match.Second.EvidenceId;

    static bool Valid(Metric metric) => metric != null && metric.Duty != Duty.Unknown && metric.Opportunities > 0
        && !string.IsNullOrWhiteSpace(metric.EvidenceId) && metric.ReferenceSize >= metric.ReferenceSizeWithoutLargestSource
        && metric.ReferenceSizeWithoutLargestSource >= 20 && ValidPercentile(metric.Percentile)
        && ValidPercentile(metric.PercentileWithoutLargestSource);

    static bool ValidPercentile(double value) => value >= 0 && value <= 100;

    static bool Robust(Episode episode, Fixture[] past, Fixture[] matches, AbilityTest[] abilities, DateTime today,
        DateTime anchor, int step)
    {
        static double Rank(Fixture m) => (m.First.Percentile + m.Second.Percentile) / 2;
        var byPerformance = matches.OrderBy(Rank).ThenBy(m => m.Id).ToArray();
        return Eligible(episode, past, matches, abilities, today, anchor, step)
            && Eligible(episode, past, matches.Where(m => m.Id != byPerformance[0].Id).ToArray(), abilities, today, anchor, step)
            && Eligible(episode, past, matches.Where(m => m.Id != byPerformance[^1].Id).ToArray(), abilities, today, anchor, step);
    }

    static bool Eligible(Episode episode, Fixture[] past, Fixture[] matches, AbilityTest[] abilities, DateTime today,
        DateTime anchor, int step)
    {
        bool down = step < 0;
        int phases = down || step == 2 ? 3 : 2;
        int days = down ? 150 : step == 2 ? 84 : 56;
        int games = down ? 18 : step == 2 ? 12 : 8;
        int minutes = down ? 1260 : step == 2 ? 900 : 540;
        if (matches.Length < games || matches.Sum(x => x.Minutes) < minutes || (matches[^1].Day - matches[0].Day).Days < days
            || matches.Select(m => m.Opponent).Distinct().Count() < 3 || matches.Any(m => !m.Senior)) return false;

        Duty first = matches[0].First.Duty, second = matches[0].Second.Duty;
        string role = matches[0].Role;
        if (matches.Any(m => m.Role != role || m.First.Duty != first || m.Second.Duty != second)) return false;
        double target = down ? 25 : step == 2 ? 80 : 75;
        var windows = matches.GroupBy(m => (m.Day - anchor).Days / 28)
            .Where(g => g.Count() >= 2 && g.Sum(m => m.Minutes) >= 120).ToArray();
        if (windows.Length < phases || windows.Any(g =>
            !Reaches(g.Average(m => m.First.Percentile), target, down) || !Reaches(g.Average(m => m.Second.Percentile), target, down)
            || !Reaches(g.Average(m => m.First.PercentileWithoutLargestSource), target, down)
            || !Reaches(g.Average(m => m.Second.PercentileWithoutLargestSource), target, down))) return false;

        int neededDuties = down || step == 2 ? 2 : 1;
        double abilityTarget = down ? 25 : step == 2 ? 85 : 75;
        int repeated = new[] { first, second }.Count(duty => WithRetest(abilities, duty, episode.EventDay, today, abilityTarget, down));
        if (repeated < neededDuties) return false;

        return QualifiesContext(episode, past, matches, first, second);
    }

    static bool Reaches(double score, double target, bool down) => down ? score <= target : score >= target;

    static bool WithRetest(AbilityTest[] tests, Duty duty, DateTime after, DateTime today, double target, bool down)
    {
        var qualifying = tests.Where(t => t != null && t.Duty == duty && t.SessionId != 0 && t.Day >= after && t.Day <= today
            && (t.Origin is Source.TrainingAssessment or Source.SkillRetest) && ValidPercentile(t.ChangePercentile)
            && Reaches(t.ChangePercentile, target, down)).OrderBy(t => t.Day).ToArray();
        return qualifying.Length >= 2 && qualifying.Any(t => t.SessionId != qualifying[0].SessionId && t.Origin == Source.SkillRetest
            && (t.Day - qualifying[0].Day).Days >= 21);
    }

    static bool QualifiesContext(Episode episode, Fixture[] past, Fixture[] now, Duty first, Duty second)
    {
        string role = now[0].Role;
        bool sameRole = past.All(m => m.Role == role && m.First.Duty == first && m.Second.Duty == second);
        bool distinctEnvironments = now.Where(m => m.Environment != 0).GroupBy(m => m.Environment)
            .Count(g => g.Count() >= 3 && g.Select(m => m.Opponent).Distinct().Count() >= 2) >= 2;
        return episode.Kind switch
        {
            Kind.AdultLevel => episode.EventSource == Source.RegistrationHistory && sameRole && past.All(m => m.Senior)
                && now.Max(m => m.Level) < past.Min(m => m.Level),
            Kind.LaterDevelopment => episode.EventSource is Source.SkillRetest or Source.RegistrationHistory
                && sameRole && (episode.EventDay - past.Min(m => m.Day)).Days >= 84 && ShowsGain(past, now, 10),
            Kind.SustainedBreakthrough => episode.EventSource is Source.MatchReport or Source.TacticalAnalysis
                && sameRole && distinctEnvironments && ShowsGain(past, now, 10),
            Kind.SustainedDecline => episode.EventSource is Source.MatchReport or Source.TacticalAnalysis
                && distinctEnvironments && sameRole && episode.RoleStableSince != default
                && episode.RoleStableSince <= episode.EventDay && episode.MedicalHistoryFrom != default
                && episode.MedicalHistoryFrom <= episode.EventDay.AddDays(-90) && episode.MedicalHistoryThrough >= now[^1].Day
                && (episode.LastInjury == default || (episode.EventDay - episode.LastInjury).Days >= 90)
                && ShowsGain(now, past, 12),
            Kind.BeyondInjuryBaseline => episode.EventSource == Source.MedicalHistory && sameRole
                && episode.FirstAvailableAfterInjury == episode.EventDay && episode.LastInjury != default
                && episode.LastInjury < episode.FirstAvailableAfterInjury && past.Max(m => m.Day) < episode.LastInjury
                && ShowsGain(past, now, 12),
            Kind.TrainingTransfer => episode.EventSource == Source.TrainingAssessment && sameRole && ShowsGain(past, now, 8),
            Kind.HighPressure => episode.EventSource == Source.MatchReport && sameRole
                && now.Where(m => m.HighPressurePhase).Select(m => m.Opponent).Distinct().Count() >= 2
                && now.Count(m => !m.HighPressurePhase) >= 2,
            Kind.RoleChange => episode.EventSource == Source.TacticalAnalysis && past.Select(m => m.Role).Distinct().Count() == 1
                && past[0].Role != role && past.Any(m => m.First.Duty != first || m.Second.Duty != second),
            Kind.AcademyToSenior => episode.EventSource == Source.RegistrationHistory && past.All(m => !m.Senior),
            Kind.LoanReturn => episode.EventSource == Source.RegistrationHistory && sameRole && episode.HomeClubTeam != 0
                && episode.LoanTeam != 0 && episode.HomeClubTeam != episode.LoanTeam &&
                past.Count(m => m.Team == episode.LoanTeam) >= 4 && past.Where(m => m.Team == episode.LoanTeam).Sum(m => m.Minutes) >= 270
                && now.All(m => m.Team == episode.HomeClubTeam) && now.Count() >= 4 && now.Sum(m => m.Minutes) >= 270,
            Kind.Goalkeeper => episode.EventSource is Source.MatchReport or Source.TacticalAnalysis
                && sameRole && now.All(m => m.Started) && KeeperDuty(first) && KeeperDuty(second) && distinctEnvironments,
            Kind.CrossSystem => episode.EventSource == Source.TacticalAnalysis && sameRole && distinctEnvironments
                && now.Where(m => m.System != 0).GroupBy(m => m.System)
                    .Count(g => g.Count() >= 3 && g.Sum(m => m.Minutes) >= 225 && g.Select(m => m.Opponent).Distinct().Count() >= 2) >= 2,
            _ => false
        };
    }

    static bool KeeperDuty(Duty duty) => duty is Duty.SaveShots or Duty.ClaimArea or Duty.Distribute;

    static bool ShowsGain(Fixture[] old, Fixture[] recent, double min) =>
        recent.Average(m => m.First.PercentileWithoutLargestSource) - old.Average(m => m.First.PercentileWithoutLargestSource) >= min
        && recent.Average(m => m.Second.PercentileWithoutLargestSource) - old.Average(m => m.Second.PercentileWithoutLargestSource) >= min;

    internal static int CompareWithRegular(int regular, int story)
    {
        if (regular != 0 && story != 0 && Math.Sign(regular) != Math.Sign(story)) return 0;
        return Math.Abs(story) > Math.Abs(regular) ? story : regular;
    }
}
