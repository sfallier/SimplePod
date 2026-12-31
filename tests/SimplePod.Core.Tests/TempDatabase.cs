using Microsoft.Data.Sqlite;

namespace SimplePod.Core.Tests;

public sealed class TempDatabase : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("simplepod-tests-").FullName;

    public string FilePath => Path.Combine(directory, "library.db");

    public void Execute(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={FilePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
    }
}
