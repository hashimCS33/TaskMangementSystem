using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Infrastructure.Identity;
using TaskManagementSystem.Infrastructure.Persistence.Configurations;

namespace TaskManagementSystem.Infrastructure.Persistence;

public sealed class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<TaskItem> Tasks => Set<TaskItem>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(user =>
        {
            user.Property(u => u.FullName)
                .IsRequired()
                .HasMaxLength(120);

            user.Property(u => u.IsActive)
                .IsRequired()
                .HasDefaultValue(true);
        });

        builder.HasSequence<int>("TaskCodeSeq", schema: "dbo")
            .StartsAt(101)
            .IncrementsBy(1);

        builder.ApplyConfiguration(new TaskItemConfiguration());
    }
}
