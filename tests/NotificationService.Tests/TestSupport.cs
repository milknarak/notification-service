using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NotificationService.Api.Domain;
using NotificationService.Api.Persistence;
using NotificationService.Api.Providers;

namespace NotificationService.Tests;

/// <summary>Spins up a real (in-memory) SQLite-backed AppDbContext for tests.</summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _connection;
    public AppDbContext Context { get; }

    public TestDb()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open(); // keep open so the in-memory db lives for the test
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;
        Context = new AppDbContext(options);
        Context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        Context.Dispose();
        _connection.Dispose();
    }
}

/// <summary>
/// Deterministic provider for dispatcher tests: returns the scripted results in
/// order, repeating the last one once the script is exhausted.
/// </summary>
public sealed class ScriptedProvider : INotificationProvider
{
    private readonly Queue<ProviderSendResult> _results;
    private ProviderSendResult _last;

    public int Calls { get; private set; }
    public NotificationChannel Channel { get; }

    public ScriptedProvider(NotificationChannel channel, params ProviderSendResult[] results)
    {
        Channel = channel;
        _results = new Queue<ProviderSendResult>(results);
        _last = results.Length > 0 ? results[^1] : ProviderSendResult.Ok();
    }

    public Task<ProviderSendResult> SendAsync(Notification notification, CancellationToken ct)
    {
        Calls++;
        if (_results.Count > 0)
            _last = _results.Dequeue();
        return Task.FromResult(_last);
    }
}
