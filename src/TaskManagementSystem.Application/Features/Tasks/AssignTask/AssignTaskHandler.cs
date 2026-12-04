using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Application.Features.Tasks.AssignTask;

public sealed class AssignTaskHandler
{
    private readonly ITaskStore _taskStore;
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly AssignTaskValidator _validator;
    private readonly TimeProvider _timeProvider;

    public AssignTaskHandler(
        ITaskStore taskStore,
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        AssignTaskValidator validator,
        TimeProvider timeProvider)
    {
        _taskStore = taskStore;
        _userService = userService;
        _currentUser = currentUser;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<Result> HandleAsync(
        AssignTaskCommand command,
        CancellationToken cancellationToken = default)
    {
        // FR-TASK-03: Only Admin can assign/reassign tasks
        if (!_currentUser.IsAuthenticated || !_currentUser.IsAdmin)
        {
            return Result.Forbidden();
        }

        var errors = _validator.Validate(command);
        if (errors.Count > 0)
        {
            return Result.ValidationFailure(errors);
        }

        var isActive = await _userService.IsActiveUserAsync(command.AssigneeUserId.Trim(), cancellationToken);
        if (!isActive)
        {
            return Result.ValidationFailure(
                new Dictionary<string, string[]> { ["AssigneeUserId"] = ["Target assignee must be an active user account."] });
        }

        var task = await _taskStore.GetByCodeForUpdateAsync(command.Code.Trim(), cancellationToken);
        if (task is null)
        {
            return Result.NotFound("Task was not found.");
        }

        task.AssignedToUserId = command.AssigneeUserId.Trim();
        task.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        return await _taskStore.SaveChangesWithConcurrencyAsync(task, command.ConcurrencyStamp, cancellationToken);
    }
}
