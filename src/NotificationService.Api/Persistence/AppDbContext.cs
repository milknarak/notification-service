using Microsoft.EntityFrameworkCore;
using NotificationService.Api.Domain;

namespace NotificationService.Api.Persistence;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<Notification>();
        entity.HasKey(n => n.Id);
        entity.Property(n => n.Recipient).IsRequired().HasMaxLength(320);
        entity.Property(n => n.Message).IsRequired();
        entity.Property(n => n.Channel).HasConversion<string>().HasMaxLength(16);
        entity.Property(n => n.Status).HasConversion<string>().HasMaxLength(16);
        entity.Property(n => n.FailureReason).HasMaxLength(1024);
        entity.HasIndex(n => n.Status);
        entity.HasIndex(n => n.CreatedAt);
    }
}
