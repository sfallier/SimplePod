using System.IO.Compression;

namespace SimplePod.Core.Import;

public static class AppleExportReader
{
    /// <summary>
    /// Reads an MTLibrary.sqlite file, or the podcast files from privacy.apple.com as CSVs or the downloaded zip.
    /// </summary>
    /// <exception cref="AppleExportException">The files can't be used.</exception>
    public static AppleExport Read(params IReadOnlyList<string> paths)
    {
        var csvFiles = new List<CsvTable>();
        foreach (var path in paths)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[16];
            var length = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            stream.Position = 0;

            if (header.AsSpan(0, length).StartsWith("SQLite format 3"u8))
            {
                return AppleDatabaseReader.Read(path);
            }

            if (header.AsSpan(0, length).StartsWith("PK"u8))
            {
                ReadZip(stream, csvFiles, depth: 0);
            }
            else
            {
                csvFiles.Add(CsvTable.Read(stream));
            }
        }

        return ApplePrivacyReader.Read(csvFiles);
    }

    private static void ReadZip(Stream stream, List<CsvTable> csvFiles, int depth)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            foreach (var entry in zip.Entries)
            {
                // Apple puts a second zip inside the one you download.
                if (entry.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && depth < 2)
                {
                    using var inner = new MemoryStream();
                    using (var content = entry.Open())
                    {
                        content.CopyTo(inner);
                    }

                    inner.Position = 0;
                    ReadZip(inner, csvFiles, depth + 1);
                }
                else if (entry.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                    && entry.Name.Contains("Podcasts", StringComparison.OrdinalIgnoreCase))
                {
                    using var content = entry.Open();
                    csvFiles.Add(CsvTable.Read(content));
                }
            }
        }
        catch (InvalidDataException e)
        {
            throw new AppleExportException("The zip file is damaged.", e);
        }
    }
}
