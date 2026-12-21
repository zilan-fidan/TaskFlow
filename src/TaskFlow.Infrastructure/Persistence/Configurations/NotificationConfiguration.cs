using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");

        builder.HasKey(notification => notification.Id);
        builder.Property(notification => notification.Id).ValueGeneratedNever();

        builder.Property(notification => notification.UserId).IsRequired();
        builder.Property(notification => notification.WorkItemId);
        builder.Property(notification => notification.Title).IsRequired();
        builder.Property(notification => notification.Message).IsRequired();
        builder.Property(notification => notification.Type).IsRequired();
        builder.Property(notification => notification.CreatedAtUtc).IsRequired();
        builder.Property(notification => notification.ReadAtUtc);

        // ReadAtUtc üzerinden hesaplanır; ayrı sütun olarak saklanmaz.
        builder.Ignore(notification => notification.IsRead);

        builder.HasIndex(notification => notification.UserId);
        builder.HasIndex(notification => notification.WorkItemId);
    }
}
