using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Features.Tasks.GetTaskById;

public sealed record GetTaskByIdQuery(string Code);

public sealed record TaskDetailsDto(
    string Code,
    string Title,
    string? Description,
    string Category,
    TaskPriority Priority,
    TaskItemStatus Status,
    string? AssigneeUserId,
    string AssigneeName,
    string AssigneeInitials,
    string CreatedByUserId,
    string CreatedByName,
    string CreatedByRole,
    bool IsCreatedByCurrentUser,
    bool IsAssignedToCurrentUser,
    DateTime CreatedAtUtc,
    DateOnly? Deadline,
    int OverdueDays,
    Guid ConcurrencyStamp);
