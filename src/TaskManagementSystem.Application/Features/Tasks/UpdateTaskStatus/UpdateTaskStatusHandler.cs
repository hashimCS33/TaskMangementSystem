using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Application.Features.Tasks.UpdateTaskStatus;

public sealed class UpdateTaskStatusHandler
{
    private readonly ITaskStore _taskStore;
    private readonly ICurrentUserService _currentUser;
    private readonly UpdateTaskStatusValidator _validator;
    private readonly TimeProvider _timeProvider;

    public UpdateTaskStatusHandler(
        ITaskStore taskStore,
        ICurrentUserService currentUser,
        UpdateTaskStatusValidator validator,
        TimeProvider timeProvider)
    {
        _taskStore = taskStore;
        _currentUser = currentUser;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<Result> HandleAsync(
        UpdateTaskStatusCommand command,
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

        var isAuthorized = _currentUser.IsAdmin
            || task.CreatedByUserId == _currentUser.UserId
            || task.AssignedToUserId == _currentUser.UserId;

        if (!isAuthorized)
        {
            return Result.Forbidden();
        }

        task.Status = command.NewStatus;
        task.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        return await _taskStore.SaveChangesWithConcurrencyAsync(task, command.ConcurrencyStamp, cancellationToken);
    }
}
