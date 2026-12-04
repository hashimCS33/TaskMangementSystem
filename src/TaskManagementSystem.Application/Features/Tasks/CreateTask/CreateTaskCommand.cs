using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Features.Tasks.CreateTask;

public sealed record CreateTaskCommand(
    string Title,
    string? Description,
    TaskPriority Priority,
    TaskItemStatus Status,
    DateOnly? Deadline,
    string? AssigneeUserId);
