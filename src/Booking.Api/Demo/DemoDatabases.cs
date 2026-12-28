using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Booking.Api.Demo;

/// <summary>
/// One SQLite file per visitor, copied from a template that holds the migrated schema and the sample
/// business. Copying a file takes milliseconds, so a fresh copy per tab is cheap, and no visitor can
/// see or change another's data because they never share a database.
/// </summary>
internal sealed partial class DemoDatabases(
    IOptions<DemoOptions> options,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<DemoDatabases> logger) : IDisposable
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastSeen = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _templateLock = new(1, 1);
    private DateTimeOffset _templateBuiltAt;

    private DemoOptions Options => options.Value;

    public void Dispose() => _templateLock.Dispose();

    private string TemplatePath => Path.Combine(Options.Folder, "template.db");

    public int ActiveCount => _lastSeen.Count;

    public IEnumerable<string> ActiveSessions => _lastSeen.Keys;

    /// <summary>Removes every copy left from an earlier run and builds a fresh template.</summary>
    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Options.Folder);
        foreach (var file in Directory.EnumerateFiles(Options.Folder, "*.db*"))
        {
            File.Delete(file);
        }

        await BuildTemplateAsync(cancellationToken);
    }

    /// <summary>A new private copy, or null when the demo is full.</summary>
    public async Task<string?> CreateAsync(CancellationToken cancellationToken)
    {
        if (_lastSeen.Count >= Options.MaxSessions)
        {
            return null;
        }

        if (time.GetUtcNow() - _templateBuiltAt > TimeSpan.FromHours(Options.TemplateMaxAgeHours))
        {
            await BuildTemplateAsync(cancellationToken);
        }

        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        await _templateLock.WaitAsync(cancellationToken);
        try
        {
            File.Copy(TemplatePath, PathFor(id));
        }
        finally
        {
            _templateLock.Release();
        }

        _lastSeen[id] = time.GetUtcNow();
        return id;
    }

    /// <summary>True, and the copy's idle timer starts again, when <paramref name="id"/> names a live copy.</summary>
    public bool TryTouch(string id)
    {
        if (!IsWellFormed(id) || !_lastSeen.ContainsKey(id))
        {
            return false;
        }

        _lastSeen[id] = time.GetUtcNow();
        return true;
    }

    /// <param name="path">The database file.</param>
    /// <param name="create">Make the file when it is missing. Only the template does; a visitor's copy that is gone stays gone.</param>
    public static string ConnectionStringFor(string path, bool create = false) =>
        // No pooling: a pooled connection would keep the file open after the copy expires.
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
        }.ToString();

    public string ConnectionStringForSession(string id) => ConnectionStringFor(PathFor(id));

    /// <summary>Deletes the copies nobody has used for <see cref="DemoOptions.IdleMinutes"/>.</summary>
    public int RemoveIdle()
    {
        var cutoff = time.GetUtcNow().AddMinutes(-Options.IdleMinutes);
        var removed = 0;
        foreach (var (id, seen) in _lastSeen)
        {
            if (seen < cutoff && _lastSeen.TryRemove(id, out _))
            {
                TryDelete(PathFor(id));
                removed++;
            }
        }

        return removed;
    }

    private static bool IsWellFormed(string id) => id.Length == 32 && id.All(char.IsAsciiHexDigitLower);

    private string PathFor(string id) => Path.Combine(Options.Folder, $"{id}.db");

    private async Task BuildTemplateAsync(CancellationToken cancellationToken)
    {
        await _templateLock.WaitAsync(cancellationToken);
        try
        {
            var building = Path.Combine(Options.Folder, "template-building.db");
            TryDelete(building);

            await using (var scope = scopes.CreateAsyncScope())
            {
                scope.ServiceProvider.GetRequiredService<DatabaseRouting>().ConnectionString = ConnectionStringFor(building, create: true);
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.Database.MigrateAsync(cancellationToken);
                await DevelopmentSeeder.SeedOwnerAsync(scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>(), SampleData.OwnerEmail, Options.OwnerPassword);
                await SampleData.SeedAsync(db, time, cancellationToken);
            }

            File.Move(building, TemplatePath, overwrite: true);
            _templateBuiltAt = time.GetUtcNow();
            LogTemplateBuilt(logger);
        }
        finally
        {
            _templateLock.Release();
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException exception)
        {
            LogDeleteFailed(logger, exception, path);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo template database built.")]
    private static partial void LogTemplateBuilt(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete demo database {Path}; the next start removes it.")]
    private static partial void LogDeleteFailed(ILogger logger, Exception exception, string path);
}
