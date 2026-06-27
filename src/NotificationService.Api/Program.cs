using Microsoft.EntityFrameworkCore;
using NotificationService.Api.Contracts;
using NotificationService.Api.Domain;
using NotificationService.Api.Persistence;
using NotificationService.Api.Providers;
using NotificationService.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ---- Persistence: SQLite (file-based, survives restarts) ----
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Data Source=notifications.db";
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(connectionString));

// ---- Options ----
var fakeOptions = builder.Configuration.GetSection("FakeProvider").Get<FakeProviderOptions>() ?? new FakeProviderOptions();
var retryOptions = builder.Configuration.GetSection("Retry").Get<RetryOptions>() ?? new RetryOptions();
builder.Services.AddSingleton(retryOptions);
// Registered in DI (not captured by the closures below) so tests can swap it deterministically.
builder.Services.AddSingleton(fakeOptions);

// ---- Providers: one fake per channel, resolved by channel ----
builder.Services.AddSingleton<INotificationProvider>(sp =>
    new FakeNotificationProvider(NotificationChannel.Email, sp.GetRequiredService<FakeProviderOptions>()));
builder.Services.AddSingleton<INotificationProvider>(sp =>
    new FakeNotificationProvider(NotificationChannel.Sms, sp.GetRequiredService<FakeProviderOptions>()));
builder.Services.AddSingleton<INotificationProviderResolver, NotificationProviderResolver>();

// ---- Dispatcher ----
builder.Services.AddSingleton<NotificationDispatcher>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Create the database/schema on startup (fine for this exercise; DESIGN.md covers migrations).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

app.UseSwagger();
app.UseSwaggerUI();

// Open the root URL straight to the Swagger UI (avoids a confusing 404 at "/").
// Hidden from the API docs — it's a convenience redirect, not part of the API surface.
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

// POST /api/notifications — accept a single item or a small batch (one-element list = single).
app.MapPost("/api/notifications", async (
    SendNotificationRequest request,
    AppDbContext db,
    NotificationDispatcher dispatcher,
    CancellationToken ct) =>
{
    if (request.Notifications is null || request.Notifications.Count == 0)
        return Results.BadRequest(new { error = "At least one notification is required." });

    // Validate + build domain objects first, so a bad item fails fast with a clear message.
    var toSend = new List<Notification>();
    for (var i = 0; i < request.Notifications.Count; i++)
    {
        var item = request.Notifications[i];
        if (!Enum.TryParse<NotificationChannel>(item.Channel, ignoreCase: true, out var channel))
            return Results.BadRequest(new { error = $"notifications[{i}].channel '{item.Channel}' is invalid. Use 'email' or 'sms'." });
        if (string.IsNullOrWhiteSpace(item.Recipient))
            return Results.BadRequest(new { error = $"notifications[{i}].recipient is required." });
        if (string.IsNullOrWhiteSpace(item.Message))
            return Results.BadRequest(new { error = $"notifications[{i}].message is required." });

        toSend.Add(Notification.CreateQueued(item.Recipient, channel, item.Message, DateTimeOffset.UtcNow));
    }

    // Persist as Queued before any send is attempted.
    db.Notifications.AddRange(toSend);
    await db.SaveChangesAsync(ct);

    // Dispatch inline (Part A scope). Each call transitions Queued -> Sent/Failed and persists.
    foreach (var n in toSend)
        await dispatcher.DispatchAsync(n, db, ct);

    var response = new SendNotificationResponse
    {
        Results = toSend.Select(NotificationResultDto.From).ToList()
    };
    return Results.Accepted($"/api/notifications", response);
});

// GET /api/notifications/{id} — status of a single notification.
app.MapGet("/api/notifications/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
{
    var n = await db.Notifications.FindAsync(new object?[] { id }, ct);
    return n is null ? Results.NotFound() : Results.Ok(NotificationResultDto.From(n));
});

// GET /api/reports/summary — counts grouped by status (the single reporting endpoint).
app.MapGet("/api/reports/summary", async (AppDbContext db, CancellationToken ct) =>
    Results.Ok(await ReportService.GetSummaryAsync(db, ct)));

app.Run();

// Exposed so the integration tests can spin up the API with WebApplicationFactory.
public partial class Program { }
