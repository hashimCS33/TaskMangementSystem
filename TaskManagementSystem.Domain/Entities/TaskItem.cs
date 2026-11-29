using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Domain.Entities;

public sealed class TaskItem
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Category { get; set; } = "Workspace Operations";
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public TaskItemStatus Status { get; set; } = TaskItemStatus.ToDo;
    public DateOnly? Deadline { get; set; }

    public string CreatedByUserId { get; set; } = string.Empty;
    public string? AssignedToUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();

    public void RegenerateConcurrencyStamp()
    {
        ConcurrencyStamp = Guid.NewGuid();
    }

    public int ComputeOverdueDays(DateOnly todayUtc)
    {
        if (Deadline is null || Status == TaskItemStatus.Done)
        {
            return 0;
        }

        var diff = todayUtc.DayNumber - Deadline.Value.DayNumber;
        return diff > 0 ? diff : 0;
    }
}
