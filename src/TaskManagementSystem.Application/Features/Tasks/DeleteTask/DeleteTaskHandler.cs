using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Application.Features.Tasks.DeleteTask;

public sealed class DeleteTaskHandler
{
    private readonly ITaskStore _taskStore;
    private readonly ICurrentUserService _currentUser;
    private readonly DeleteTaskValidator _validator;

    public DeleteTaskHandler(
        ITaskStore taskStore,
        ICurrentUserService currentUser,
        DeleteTaskValidator validator)
    {
        _taskStore = taskStore;
        _currentUser = currentUser;
        _validator = validator;
    }

    public async Task<Result> HandleAsync(
        DeleteTaskCommand command,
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

        _taskStore.Remove(task);
        return await _taskStore.SaveChangesWithConcurrencyAsync(null, null, cancellationToken);
    }
}
