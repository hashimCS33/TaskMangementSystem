using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Features.Tasks.UpdateTask;

public sealed record UpdateTaskCommand(
    string Code,
    string Title,
    string? Description,
    TaskPriority Priority,
    TaskItemStatus Status,
    DateOnly? Deadline,
    string? AssigneeUserId,
    Guid ConcurrencyStamp);
