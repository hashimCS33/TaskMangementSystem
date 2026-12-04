using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Entities;

namespace TaskManagementSystem.Application.Features.Tasks.CreateTask;

public sealed class CreateTaskHandler
{
    private readonly ITaskStore _taskStore;
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly CreateTaskValidator _validator;
    private readonly TimeProvider _timeProvider;

    public CreateTaskHandler(
        ITaskStore taskStore,
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        CreateTaskValidator validator,
        TimeProvider timeProvider)
    {
        _taskStore = taskStore;
        _userService = userService;
        _currentUser = currentUser;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<Result<string>> HandleAsync(
        CreateTaskCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(_currentUser.UserId))
        {
            return Result<string>.Forbidden();
        }

        var errors = _validator.Validate(command);
        if (errors.Count > 0)
        {
            return Result<string>.ValidationFailure(errors);
        }

        // FR-TASK-03: Admin may assign to any active user; User always creates tasks assigned to themselves (prevents overposting)
        string resolvedAssigneeId;
        if (_currentUser.IsAdmin && !string.IsNullOrWhiteSpace(command.AssigneeUserId))
        {
            var isActive = await _userService.IsActiveUserAsync(command.AssigneeUserId, cancellationToken);
            if (!isActive)
            {
                return Result<string>.ValidationFailure(
                    new Dictionary<string, string[]> { ["AssigneeId"] = ["Selected assignee must be an active user account."] });
            }
            resolvedAssigneeId = command.AssigneeUserId;
        }
        else
        {
            resolvedAssigneeId = _currentUser.UserId;
        }

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var code = await _taskStore.GenerateNextCodeAsync(cancellationToken);

        var task = new TaskItem
        {
            Code = code,
            Title = command.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim(),
            Category = "Workspace Operations",
            Priority = command.Priority,
            Status = command.Status,
            Deadline = command.Deadline,
            CreatedByUserId = _currentUser.UserId,
            AssignedToUserId = resolvedAssigneeId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            ConcurrencyStamp = Guid.NewGuid()
        };

        _taskStore.Add(task);
        var saveResult = await _taskStore.SaveChangesWithConcurrencyAsync(null, null, cancellationToken);
        if (!saveResult.IsSuccess)
        {
            return Result<string>.Failure(saveResult.ErrorMessage ?? "Failed to save task.");
        }

        return Result<string>.Success(task.Code);
    }
}
