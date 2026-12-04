using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Domain.Enums;
using Xunit;

namespace TaskManagementSystem.UnitTests.Domain;

public sealed class TaskItemTests
{
    [Fact]
    public void RegenerateConcurrencyStamp_AlwaysProducesNewNonEmptyGuid()
    {
        var task = new TaskItem();
        var original = task.ConcurrencyStamp;

        task.RegenerateConcurrencyStamp();

        Assert.NotEqual(Guid.Empty, task.ConcurrencyStamp);
        Assert.NotEqual(original, task.ConcurrencyStamp);
    }

    [Fact]
    public void ComputeOverdueDays_ReturnsPositiveDays_WhenPastDeadlineAndNotDone()
    {
        var task = new TaskItem
        {
            Deadline = new DateOnly(2026, 11, 25),
            Status = TaskItemStatus.InProgress
        };

        var overdue = task.ComputeOverdueDays(new DateOnly(2026, 11, 29));

        Assert.Equal(4, overdue);
    }

    [Fact]
    public void ComputeOverdueDays_ReturnsZero_WhenStatusIsDoneOrNoDeadline()
    {
        var doneTask = new TaskItem
        {
            Deadline = new DateOnly(2026, 11, 20),
            Status = TaskItemStatus.Done
        };
        var noDeadlineTask = new TaskItem
        {
            Deadline = null,
            Status = TaskItemStatus.ToDo
        };

        Assert.Equal(0, doneTask.ComputeOverdueDays(new DateOnly(2026, 11, 29)));
        Assert.Equal(0, noDeadlineTask.ComputeOverdueDays(new DateOnly(2026, 11, 29)));
    }
}
