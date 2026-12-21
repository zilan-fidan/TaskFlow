using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Entities;

namespace TaskFlow.Infrastructure.Persistence.Configurations;

public sealed class WorkItemConfiguration : IEntityTypeConfiguration<WorkItem>
{
    public void Configure(EntityTypeBuilder<WorkItem> builder)
    {
        builder.ToTable("WorkItems");

        builder.HasKey(workItem => workItem.Id);
        builder.Property(workItem => workItem.Id).ValueGeneratedNever();

        builder.Property(workItem => workItem.ProjectId).IsRequired();
        builder.Property(workItem => workItem.Title).IsRequired();
        builder.Property(workItem => workItem.Description);
        builder.Property(workItem => workItem.Status).IsRequired();
        builder.Property(workItem => workItem.Priority).IsRequired();
        builder.Property(workItem => workItem.DueAtUtc);
        builder.Property(workItem => workItem.Position).IsRequired();
        builder.Property(workItem => workItem.CreatedAtUtc).IsRequired();
        builder.Property(workItem => workItem.UpdatedAtUtc).IsRequired();
        builder.Property(workItem => workItem.CompletedAtUtc);

        // Kanban sütunlarını sıralı okumak için. ProjectId ilk sütun olduğu için
        // ProjectId sorgularını ve yabancı anahtarı da karşılar.
        builder.HasIndex(workItem => new { workItem.ProjectId, workItem.Status, workItem.Position });

        builder.HasMany<Notification>()
            .WithOne()
            .HasForeignKey(notification => notification.WorkItemId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
