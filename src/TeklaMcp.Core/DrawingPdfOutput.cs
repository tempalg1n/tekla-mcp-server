using System;
using System.IO;
using System.Text;

namespace TeklaMcp.Core;

public static class DrawingPdfOutput
{
    /// <summary>Check for a fresh print output with the PDF header and end marker.</summary>
    public static bool IsNewPdf(string path, DateTime previousWrite, long previousLength)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length < 10 ||
                (file.Length == previousLength && file.LastWriteTimeUtc == previousWrite)) return false;
            using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(5)) != "%PDF-") return false;
                stream.Position = Math.Max(0, stream.Length - 1024);
                var tail = Encoding.ASCII.GetString(reader.ReadBytes(1024));
                return tail.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal);
            }
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
