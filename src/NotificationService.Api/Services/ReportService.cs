using Microsoft.EntityFrameworkCore;
using NotificationService.Api.Contracts;
using NotificationService.Api.Domain;
using NotificationService.Api.Persistence;

namespace NotificationService.Api.Services;

public static class ReportService
{
    public static async Task<ReportSummaryDto> GetSummaryAsync(AppDbContext db, CancellationToken ct)
    {
        var counts = await db.Notifications
            .GroupBy(n => n.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int CountFor(NotificationStatus s) => counts.FirstOrDefault(c => c.Status == s)?.Count ?? 0;

        var summary = new ReportSummaryDto
        {
            Queued = CountFor(NotificationStatus.Queued),
            Sent = CountFor(NotificationStatus.Sent),
            Failed = CountFor(NotificationStatus.Failed),
        };
        summary.Total = summary.Queued + summary.Sent + summary.Failed;
        return summary;
    }
}
