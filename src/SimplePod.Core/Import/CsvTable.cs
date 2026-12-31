using System.Text;

namespace SimplePod.Core.Import;

internal sealed class CsvTable
{
    private readonly Dictionary<string, int> columns = [];

    private CsvTable(List<List<string>> rows)
    {
        if (rows.Count > 0)
        {
            for (var i = 0; i < rows[0].Count; i++)
            {
                columns.TryAdd(Key(rows[0][i]), i);
            }
        }

        Rows = rows.Skip(1).ToList();
    }

    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }

    public static CsvTable Read(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return new CsvTable(Parse(reader.ReadToEnd()));
    }

    public bool Has(string column) => columns.ContainsKey(Key(column));

    public string? Get(IReadOnlyList<string> row, string column) =>
        columns.TryGetValue(Key(column), out var index) && index < row.Count && !string.IsNullOrWhiteSpace(row[index])
            ? row[index].Trim()
            : null;

    // "Has been played?" and "Has Been Played" are the same column.
    private static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        void EndRow()
        {
            row.Add(field.ToString());
            field.Clear();
            if (row.Count > 1 || row[0].Length > 0)
            {
                rows.Add(row);
            }

            row = [];
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n')
            {
                EndRow();
            }
            else if (c != '\r')
            {
                field.Append(c);
            }
        }

        EndRow();
        return rows;
    }
}
