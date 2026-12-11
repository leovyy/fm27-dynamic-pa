using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

internal static class PaMailArchive
{
    // Keep the same column order consumed by the existing report UI and read-state keys.
    private static readonly string[] Columns =
    {
        "date", "name", "club", "comp", "age", "pos", "pa_from", "pa_to",
        "tag", "text", "uid", "conf", "n", "min", "kind", "s", "club_uid"
    };

    internal static string EscapeJsonString(string value)
    {
        return JsonEncodedText.Encode(value ?? "", JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
    }

    internal static List<string[]> ReadRows(string directory, int limit, DateTime baseline, DateTime currentDay)
    {
        var rows = new List<string[]>();
        if (!Directory.Exists(directory) || limit <= 0) return rows;

        var files = Directory.GetFiles(directory, "*.jsonl");
        Array.Sort(files, StringComparer.Ordinal);
        for (int index = files.Length - 1; index >= 0 && rows.Count < limit; index--)
        {
            string[] lines = File.ReadAllLines(files[index], Encoding.UTF8);
            for (int line = lines.Length - 1; line >= 0 && rows.Count < limit; line--)
            {
                if (TryReadRow(lines[line], baseline, currentDay, out string[] row))
                    rows.Add(row);
            }
        }
        return rows;
    }

    private static bool TryReadRow(string line, DateTime baseline, DateTime currentDay, out string[] row)
    {
        row = null;
        if (string.IsNullOrWhiteSpace(line) || line.Length > 65536) return false;

        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 16 });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (!fields.TryAdd(property.Name, property.Value)) return false;
            }
            if (!DateTime.TryParseExact(ReadField(fields, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime date)
                || date <= baseline.Date || date > currentDay.Date)
                return false;

            if (!uint.TryParse(ReadField(fields, "uid"), NumberStyles.None, CultureInfo.InvariantCulture, out uint uid)
                || uid == 0
                || !TryReadPa(fields, "pa_from", out int before)
                || !TryReadPa(fields, "pa_to", out int after)
                || before == after)
                return false;

            row = new string[Columns.Length];
            for (int index = 0; index < Columns.Length; index++)
                row[index] = ReadField(fields, Columns[index]);
            if (string.IsNullOrWhiteSpace(row[1])) row[1] = "球员#" + uid.ToString(CultureInfo.InvariantCulture);
            row[6] = before.ToString(CultureInfo.InvariantCulture);
            row[7] = after.ToString(CultureInfo.InvariantCulture);
            row[10] = uid.ToString(CultureInfo.InvariantCulture);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadPa(Dictionary<string, JsonElement> fields, string key, out int value)
    {
        return int.TryParse(ReadField(fields, key), NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value >= 1 && value <= 200;
    }

    private static string ReadField(Dictionary<string, JsonElement> fields, string key)
    {
        if (!fields.TryGetValue(key, out JsonElement value)) return "";
        if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? "";
        return value.ValueKind == JsonValueKind.Number ? value.GetRawText() : "";
    }
}

