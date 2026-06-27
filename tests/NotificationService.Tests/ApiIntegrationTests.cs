using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NotificationService.Api.Contracts;
using NotificationService.Api.Persistence;
using NotificationService.Api.Providers;
using Xunit;

namespace NotificationService.Tests;

/// <summary>End-to-end smoke test through the real HTTP pipeline + SQLite.</summary>
public class ApiIntegrationTests : IClassFixture<ApiIntegrationTests.DeterministicFactory>
{
    private readonly DeterministicFactory _factory;

    public ApiIntegrationTests(DeterministicFactory factory) => _factory = factory;

    [Fact]
    public async Task Post_Then_Report_ReflectsSentNotifications()
    {
        var client = _factory.CreateClient();

        var request = new SendNotificationRequest
        {
            Notifications =
            {
                new NotificationItemDto { Recipient = "a@b.com", Channel = "email", Message = "hello" },
                new NotificationItemDto { Recipient = "0812345678", Channel = "sms", Message = "hi" },
            }
        };

        var post = await client.PostAsJsonAsync("/api/notifications", request);
        Assert.Equal(HttpStatusCode.Accepted, post.StatusCode);

        var body = await post.Content.ReadFromJsonAsync<SendNotificationResponse>();
        Assert.NotNull(body);
        Assert.Equal(2, body!.Results.Count);
        Assert.All(body.Results, r => Assert.Equal("Sent", r.Status)); // rates forced to 0 => all succeed

        var summary = await client.GetFromJsonAsync<ReportSummaryDto>("/api/reports/summary");
        Assert.NotNull(summary);
        Assert.True(summary!.Sent >= 2);
        Assert.Equal(summary.Queued + summary.Sent + summary.Failed, summary.Total);
    }

    [Fact]
    public async Task Post_InvalidChannel_Returns400()
    {
        var client = _factory.CreateClient();
        var request = new SendNotificationRequest
        {
            Notifications = { new NotificationItemDto { Recipient = "a@b.com", Channel = "carrier-pigeon", Message = "x" } }
        };

        var post = await client.PostAsJsonAsync("/api/notifications", request);

        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
    }

    /// <summary>
    /// Forces the fake provider to always succeed and points the DbContext at a
    /// throwaway db file. Overrides happen at the DI layer (ConfigureTestServices),
    /// which runs *after* the app's registrations — unlike config overrides, which
    /// Program.cs reads eagerly before they'd apply.
    /// </summary>
    public sealed class DeterministicFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbPath =
            Path.Combine(Path.GetTempPath(), $"notif-test-{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureTestServices(services =>
            {
                // All-success provider behaviour → deterministic assertions.
                services.RemoveAll<FakeProviderOptions>();
                services.AddSingleton(new FakeProviderOptions
                {
                    BaseDelayMs = 0,
                    SlowRate = 0,
                    TransientFailureRate = 0,
                    PermanentFailureRate = 0,
                });

                // Point EF Core at an isolated throwaway database.
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.AddDbContext<AppDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && File.Exists(_dbPath))
            {
                try { File.Delete(_dbPath); } catch { /* best effort */ }
            }
        }
    }
}
