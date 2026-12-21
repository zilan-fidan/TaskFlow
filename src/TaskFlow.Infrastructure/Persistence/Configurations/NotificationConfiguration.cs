using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public const string DeadlineReminderIndexName = "IX_Notifications_DeadlineReminder";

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
        builder.Property(notification => notification.ReminderDueAtUtc);

        // ReadAtUtc üzerinden hesaplanır; ayrı sütun olarak saklanmaz.
        builder.Ignore(notification => notification.IsRead);

        builder.HasIndex(notification => notification.UserId);
        builder.HasIndex(notification => notification.WorkItemId);

        // Aynı kullanıcı, görev, tür ve teslim tarihi için yalnızca bir otomatik hatırlatma olabilir.
        // Filtre, hatırlatma tarihi olmayan bildirimleri (ör. StatusChanged) ve görevi silinmiş
        // (WorkItemId = null) kayıtları kapsam dışı bırakır.
        builder.HasIndex(notification => new
            {
                notification.UserId,
                notification.WorkItemId,
                notification.Type,
                notification.ReminderDueAtUtc
            })
            .IsUnique()
            .HasFilter("\"WorkItemId\" IS NOT NULL AND \"ReminderDueAtUtc\" IS NOT NULL")
            .HasDatabaseName(DeadlineReminderIndexName);
    }
}
