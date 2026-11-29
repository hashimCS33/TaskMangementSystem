using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Application.Features.Tasks.UpdateTask;

public sealed class UpdateTaskHandler
{
    private readonly ITaskStore _taskStore;
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly UpdateTaskValidator _validator;
    private readonly TimeProvider _timeProvider;

    public UpdateTaskHandler(
        ITaskStore taskStore,
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        UpdateTaskValidator validator,
        TimeProvider timeProvider)
    {
        _taskStore = taskStore;
        _userService = userService;
        _currentUser = currentUser;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<Result> HandleAsync(
        UpdateTaskCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(_currentUser.UserId))
        {
            return Result.Forbidden();
        }

        var errors = _validator.Validate(command);
        if (errors.Count > 0)
        {
            return Result.ValidationFailure(errors);
        }

        var task = await _taskStore.GetByCodeForUpdateAsync(command.Code.Trim(), cancellationToken);
        if (task is null)
        {
            return Result.NotFound("Task was not found.");
        }

        // Resource-level authorization (FR-RBAC-02 / FR-RBAC-03) — prevents IDOR
        var isAuthorized = _currentUser.IsAdmin
            || task.CreatedByUserId == _currentUser.UserId
            || task.AssignedToUserId == _currentUser.UserId;

        if (!isAuthorized)
        {
            return Result.Forbidden();
        }

        // Only Admin can modify AssigneeUserId (prevents overposting/privilege escalation by User)
        if (_currentUser.IsAdmin && !string.IsNullOrWhiteSpace(command.AssigneeUserId) && command.AssigneeUserId != task.AssignedToUserId)
        {
            var isActive = await _userService.IsActiveUserAsync(command.AssigneeUserId, cancellationToken);
            if (!isActive)
            {
                return Result.ValidationFailure(
                    new Dictionary<string, string[]> { ["AssigneeId"] = ["Selected assignee must be an active user account."] });
            }
            task.AssignedToUserId = command.AssigneeUserId;
        }

        task.Title = command.Title.Trim();
        task.Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim();
        task.Priority = command.Priority;
        task.Status = command.Status;
        task.Deadline = command.Deadline;
        task.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        return await _taskStore.SaveChangesWithConcurrencyAsync(task, command.ConcurrencyStamp, cancellationToken);
    }
}
