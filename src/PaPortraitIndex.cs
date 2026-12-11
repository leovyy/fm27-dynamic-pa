using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;

internal static class PaPortraitIndex
{
    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg" };

    internal static Dictionary<string, string> Build(string root, IEnumerable<string> packs)
    {
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(root)) return index;

        var options = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 64 * 1024 * 1024
        };

        foreach (string pack in packs)
        {
            string config = Path.Combine(pack, "config.xml");
            if (!IsSafeFile(root, config)) continue;
            var mappings = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                using var reader = XmlReader.Create(config, options);
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "record") continue;
                    string key = PortraitKey(reader.GetAttribute("to"));
                    string source = reader.GetAttribute("from");
                    if (key == null || string.IsNullOrWhiteSpace(source) || Path.IsPathRooted(source)
                        || source.IndexOfAny(Path.GetInvalidPathChars()) >= 0
                        || source.Contains(':') || Array.IndexOf(source.Split('\\', '/'), "..") >= 0
                        || index.ContainsKey(key) || mappings.ContainsKey(key)) continue;
                    string path = FindAsset(root, pack, source);
                    if (path != null) mappings.Add(key, path);
                }
            }
            catch (XmlException) { continue; }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (var pair in mappings) index.TryAdd(pair.Key, pair.Value);
        }
        return index;
    }

    internal static string Resolve(Dictionary<string, string> index, string uid)
    {
        if (!uint.TryParse(uid, NumberStyles.None, CultureInfo.InvariantCulture, out uint value) || value == 0)
            return null;
        string key = value.ToString(CultureInfo.InvariantCulture);
        index.TryGetValue(key, out string normal);
        index.TryGetValue("r-" + key, out string generated);
        if (normal != null && generated != null && !string.Equals(normal, generated, StringComparison.OrdinalIgnoreCase))
            return null;
        return normal ?? generated;
    }

    private static string PortraitKey(string target)
    {
        if (target == null) return null;
        var pieces = target.Split('/');
        if (pieces.Length != 5 || pieces[0] != "graphics" || pieces[1] != "pictures"
            || pieces[2] != "person" || pieces[4] != "portrait") return null;
        string token = pieces[3];
        bool regen = token.StartsWith("r-", StringComparison.Ordinal);
        if (!uint.TryParse(regen ? token.Substring(2) : token, NumberStyles.None, CultureInfo.InvariantCulture,
            out uint uid) || uid == 0) return null;
        return (regen ? "r-" : "") + uid.ToString(CultureInfo.InvariantCulture);
    }

    private static string FindAsset(string root, string pack, string relative)
    {
        try
        {
            string path = Path.GetFullPath(Path.Combine(pack, relative));
            foreach (string extension in ImageExtensions)
            {
                string candidate = path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? path : path + extension;
                if (IsSafeFile(root, candidate)) return candidate;
            }
        }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
        return null;
    }

    internal static bool IsSafeFile(string root, string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            string boundary = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            string fullPath = Path.GetFullPath(path);
            if (!fullPath.StartsWith(boundary + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return false;

            for (string entry = fullPath; !string.Equals(entry, boundary, StringComparison.OrdinalIgnoreCase);
                entry = Path.GetDirectoryName(entry))
            {
                if (entry == null || (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

