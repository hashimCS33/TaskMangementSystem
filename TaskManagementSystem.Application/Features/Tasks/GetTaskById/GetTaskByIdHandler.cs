using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Application.Features.Tasks.GetTaskById;

public sealed class GetTaskByIdHandler
{
    private readonly ITaskStore _taskStore;
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly GetTaskByIdValidator _validator;
    private readonly TimeProvider _timeProvider;

    public GetTaskByIdHandler(
        ITaskStore taskStore,
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        GetTaskByIdValidator validator,
        TimeProvider timeProvider)
    {
        _taskStore = taskStore;
        _userService = userService;
        _currentUser = currentUser;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<Result<TaskDetailsDto>> HandleAsync(
        GetTaskByIdQuery query,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(_currentUser.UserId))
        {
            return Result<TaskDetailsDto>.Forbidden();
        }

        var errors = _validator.Validate(query);
        if (errors.Count > 0)
        {
            return Result<TaskDetailsDto>.ValidationFailure(errors);
        }

        var task = await _taskStore.GetByCodeAsNoTrackingAsync(query.Code.Trim(), cancellationToken);
        if (task is null)
        {
            return Result<TaskDetailsDto>.NotFound("Task was not found.");
        }

        // Resource-level authorization (FR-RBAC-02 / FR-RBAC-03) — prevents IDOR
        var isAuthorized = _currentUser.IsAdmin
            || task.CreatedByUserId == _currentUser.UserId
            || task.AssignedToUserId == _currentUser.UserId;

        if (!isAuthorized)
        {
            return Result<TaskDetailsDto>.Forbidden();
        }

        var ids = new[] { task.CreatedByUserId, task.AssignedToUserId }
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct();

        var users = await _userService.GetUsersByIdsAsync(ids, cancellationToken);
        var assigneeName = !string.IsNullOrWhiteSpace(task.AssignedToUserId) && users.TryGetValue(task.AssignedToUserId, out var a)
            ? a.FullName
            : "Unassigned";
        var creator = users.TryGetValue(task.CreatedByUserId, out var c) ? c : null;

        var todayUtc = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var dto = new TaskDetailsDto(
            task.Code,
            task.Title,
            task.Description,
            task.Category,
            task.Priority,
            task.Status,
            task.AssignedToUserId,
            assigneeName,
            BuildInitials(assigneeName),
            task.CreatedByUserId,
            creator?.FullName ?? "Unknown",
            creator?.Role ?? "User",
            task.CreatedByUserId == _currentUser.UserId,
            task.AssignedToUserId == _currentUser.UserId,
            task.CreatedAtUtc,
            task.Deadline,
            task.ComputeOverdueDays(todayUtc),
            task.ConcurrencyStamp);

        return Result<TaskDetailsDto>.Success(dto);
    }

    private static string BuildInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "??";
        if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
