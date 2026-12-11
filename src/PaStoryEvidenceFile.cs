using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal static class PaStoryEvidenceFile
{
    internal const string FileName = "story-evidence.v1.json";
    private const int MaximumBytes = 8 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 12,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    internal sealed class Packet
    {
        public string Schema { get; init; }
        public string Career { get; init; }
        public DateTime RecordedAsOf { get; init; }
        public PaStoryRules.Episode[] Episodes { get; init; }
    }

    internal static Dictionary<uint, PaStoryRules.Episode[]> Read(string directory, string career, DateTime today)
    {
        if (string.IsNullOrEmpty(career) || !career.StartsWith("saved-", StringComparison.Ordinal)) return new();
        return ReadFile(Path.Combine(directory, FileName), career, today);
    }

    private static Dictionary<uint, PaStoryRules.Episode[]> ReadFile(string path, string career, DateTime today)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return new();
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length == 0 || input.Length > MaximumBytes) throw new InvalidDataException("故事证据文件大小无效");
        var packet = JsonSerializer.Deserialize<Packet>(input, Options);
        if (packet?.Schema != "fm27-pa-story-evidence/1" || !string.Equals(packet.Career, career, StringComparison.Ordinal)
            || packet.RecordedAsOf == default || packet.RecordedAsOf > today || packet.Episodes == null || packet.Episodes.Length > 1200)
            throw new InvalidDataException("故事证据的版本、存档身份、日期或数量无效");

        // An ambiguous player/type is safer to quarantine than to select by file order.
        var episodes = packet.Episodes.Where(episode => episode != null && episode.Player != 0 && episode.EventDay <= packet.RecordedAsOf
            && episode.MedicalHistoryThrough <= packet.RecordedAsOf
            && episode.FollowUp != null && episode.FollowUp.All(m => m != null && m.Day <= packet.RecordedAsOf)
            && episode.Abilities != null && episode.Abilities.All(t => t != null && t.Day <= packet.RecordedAsOf));
        return episodes.GroupBy(episode => (episode.Player, episode.Kind)).Where(group => group.Count() == 1)
            .Select(group => group.First()).GroupBy(episode => episode.Player).ToDictionary(group => group.Key, group => group.ToArray());
    }
}
