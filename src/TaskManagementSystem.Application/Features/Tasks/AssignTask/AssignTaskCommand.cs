namespace TaskManagementSystem.Application.Features.Tasks.AssignTask;

public sealed record AssignTaskCommand(
    string Code,
    string AssigneeUserId,
    Guid ConcurrencyStamp);
