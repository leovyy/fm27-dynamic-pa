using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static class PaSnapshotFile
{
    internal static void Publish(string path, IEnumerable<string> lines)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var text = new StreamWriter(output, new UTF8Encoding(false), 4096, leaveOpen: true))
                    foreach (string line in lines) text.WriteLine(line);

                output.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                File.Replace(temporary, path, path + ".bak", ignoreMetadataErrors: true);
            else
                File.Move(temporary, path);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

