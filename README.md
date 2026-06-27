# Notification Service

A small but **runnable** notification service built with **.NET 8 / ASP.NET Core Minimal API**, **EF Core + SQLite**, and **xUnit**.

It accepts notification requests (single or small batch), sends them through a pluggable provider abstraction (with a configurable fake provider that simulates success / transient failure / slowness), persists the delivery status of each notification, and exposes a reporting endpoint that summarises counts by status.

---

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download) (the repo targets `net8.0`)
- No external services required — SQLite is file-based and created automatically on startup.

## Project layout

```
NotificationService.sln
src/NotificationService.Api/
  Domain/         # Notification entity + state-machine logic, enums
  Persistence/    # EF Core AppDbContext (SQLite)
  Providers/      # INotificationProvider + FakeNotificationProvider (3 behaviours) + resolver
  Services/       # NotificationDispatcher (retry), ReportService
  Contracts/      # request/response DTOs
  Program.cs      # DI wiring + Minimal API endpoints
tests/NotificationService.Tests/   # xUnit: state machine, dispatcher/retry, report, API integration
DESIGN.md         # Part B design write-up
NOTES.md          # working notes
```

## Run

```bash
dotnet run --project src/NotificationService.Api
```

On startup the app creates `notifications.db` (SQLite) and prints the listening URL (e.g. `http://localhost:5113`). Swagger UI is available at `/swagger`.

> The port comes from `src/NotificationService.Api/Properties/launchSettings.json`. Examples below assume `http://localhost:5113` — adjust if yours differs.

## Test

```bash
dotnet test
```

Covers core logic: state transitions, dispatcher retry behaviour, report counting, and an end-to-end API test.

---

## API

### `POST /api/notifications`
Send one item or a small batch. A single notification is just a one-element list.

Request body:
```json
{
  "notifications": [
    { "recipient": "a@b.com",   "channel": "email", "message": "Hello!" },
    { "recipient": "0812345678", "channel": "sms",  "message": "Hi via SMS" }
  ]
}
```

- `channel` is `"email"` or `"sms"` (case-insensitive). An unknown channel returns **400** with a clear message.
- Response is **202 Accepted** with the per-item result (each already processed inline in Part A):

```json
{
  "results": [
    { "id": "…", "recipient": "a@b.com", "channel": "Email", "status": "Sent",   "failureReason": null, "attempts": 1 },
    { "id": "…", "recipient": "0812345678", "channel": "Sms", "status": "Failed", "failureReason": "Sms provider temporarily unavailable (503/timeout).", "attempts": 3 }
  ]
}
```

### `GET /api/notifications/{id}`
Returns the current status of a single notification (404 if unknown).

### `GET /api/reports/summary`
The single reporting endpoint — counts grouped by status:
```json
{ "queued": 0, "sent": 24, "failed": 1, "total": 25 }
```

---

## Quick examples

### PowerShell
```powershell
$base = "http://localhost:5113"

# Single
Invoke-RestMethod "$base/api/notifications" -Method Post -ContentType "application/json" -Body (@{
  notifications = @(@{ recipient="a@b.com"; channel="email"; message="Hello!" })
} | ConvertTo-Json)

# Batch
Invoke-RestMethod "$base/api/notifications" -Method Post -ContentType "application/json" -Body (@{
  notifications = @(
    @{ recipient="a@b.com"; channel="email"; message="Hi 1" },
    @{ recipient="0812345678"; channel="sms"; message="Hi 2" }
  )
} | ConvertTo-Json)

# Report
Invoke-RestMethod "$base/api/reports/summary"
```

### curl
```bash
curl -X POST http://localhost:5113/api/notifications \
  -H "Content-Type: application/json" \
  -d '{"notifications":[{"recipient":"a@b.com","channel":"email","message":"Hello!"}]}'

curl http://localhost:5113/api/reports/summary
```

---

## Fake provider behaviour (configurable)

The fake provider models three behaviours; tune them in `src/NotificationService.Api/appsettings.json`:

```json
"FakeProvider": {
  "BaseDelayMs": 20,            
  "SlowRate": 0.20,          
  "SlowDelayMs": 800,
  "TransientFailureRate": 0.30, 
  "PermanentFailureRate": 0.05, 
  "Seed": null                  
},
"Retry": {
  "MaxAttempts": 3,             
  "BaseBackoffMs": 100          
}
```

- **Success** → status `Sent`.
- **Transient failure** → retried up to `MaxAttempts`; if it recovers → `Sent`, else `Failed` (reason recorded).
- **Slow** → adds `SlowDelayMs` to that send.
- **Permanent failure** → `Failed` immediately, not retried.

To force deterministic, all-success behaviour, set the three rates to `0`.
