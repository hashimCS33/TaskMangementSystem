using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Infrastructure.Identity;

namespace TaskManagementSystem.Infrastructure.Persistence.Configurations;

public sealed class TaskItemConfiguration : IEntityTypeConfiguration<TaskItem>
{
    public void Configure(EntityTypeBuilder<TaskItem> builder)
    {
        builder.ToTable("Tasks");

        builder.HasKey(t => t.Id);

        builder.Property(t => t.Code)
            .IsRequired()
            .HasMaxLength(20);

        builder.Property(t => t.Title)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(t => t.Description)
            .HasMaxLength(2000);

        builder.Property(t => t.Category)
            .IsRequired()
            .HasMaxLength(80);

        builder.Property(t => t.Priority)
            .IsRequired();

        builder.Property(t => t.Status)
            .IsRequired();

        builder.Property(t => t.CreatedByUserId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(t => t.AssignedToUserId)
            .HasMaxLength(450);

        builder.Property(t => t.CreatedAtUtc)
            .IsRequired();

        builder.Property(t => t.UpdatedAtUtc)
            .IsRequired();

        builder.Property(t => t.ConcurrencyStamp)
            .IsRequired()
            .IsConcurrencyToken();

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(t => t.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(t => t.AssignedToUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => t.Code).IsUnique();
        builder.HasIndex(t => t.AssignedToUserId);
        builder.HasIndex(t => t.CreatedByUserId);
        builder.HasIndex(t => t.Status);
        builder.HasIndex(t => t.Deadline);

        // OPT-004: Composite indexes for default Dashboard pagination & filtered status/priority queries
        builder.HasIndex(t => new { t.CreatedAtUtc, t.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_Tasks_CreatedAtUtc_Id");

        builder.HasIndex(t => new { t.Status, t.Priority, t.CreatedAtUtc, t.Id })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("IX_Tasks_Status_Priority_CreatedAtUtc_Id");
    }
}
