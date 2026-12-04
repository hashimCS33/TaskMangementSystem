using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Features.Tasks.UpdateTaskStatus;

public sealed record UpdateTaskStatusCommand(
    string Code,
    TaskItemStatus NewStatus,
    Guid ConcurrencyStamp);
