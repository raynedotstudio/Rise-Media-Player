using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Helpers;

namespace Screenbox.Core.Services;

/// <summary>
/// Implements <see cref="IDatabaseService"/> using a single SQLite file stored in the
/// app's local data folder.
/// </summary>
public sealed partial class DatabaseService : IDatabaseService
{
    private const string DbFileName = "screenbox.db";
    private const string LegacyPlaylistsFolderName = "Playlists";
    private static readonly string[] LegacyLocalFileNames = ["songs.bin", "videos.bin"];

    /// <summary>
    /// Gets the folder path where the database and migration files are stored.
    /// Defaults to <see cref="CorePaths.AppDataFolder"/> if not specified.
    /// </summary>
    public string DbFolderPath { get; set; } = string.Empty;

    private string? _connectionString;
    private readonly ILogger<DatabaseService> _logger;
    private readonly object _initLock = new();
    private Task? _initializationTask;

    public DatabaseService(ILogger<DatabaseService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        if (string.IsNullOrEmpty(DbFolderPath))
        {
            DbFolderPath = CorePaths.AppDataFolder;
        }

        await EnsureInitializedAsync();
    }

    private SqliteConnection CreateConnection()
    {
        if (_connectionString is null)
        {
            throw new InvalidOperationException("DatabaseService is not initialized. Call InitializeAsync before creating connections.");
        }

        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys=ON;";
        cmd.ExecuteNonQuery();

        return connection;
    }
}
