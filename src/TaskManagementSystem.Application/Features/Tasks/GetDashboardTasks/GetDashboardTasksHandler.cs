using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Entities;

namespace TaskManagementSystem.Application.Features.Tasks.GetDashboardTasks;

public sealed class GetDashboardTasksHandler
{
    private readonly ITaskStore _taskStore;
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly GetDashboardTasksValidator _validator;
    private readonly TimeProvider _timeProvider;

    public GetDashboardTasksHandler(
        ITaskStore taskStore,
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        GetDashboardTasksValidator validator,
        TimeProvider timeProvider)
    {
        _taskStore = taskStore;
        _userService = userService;
        _currentUser = currentUser;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<Result<DashboardTasksDto>> HandleAsync(
        GetDashboardTasksQuery query,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(_currentUser.UserId))
        {
            return Result<DashboardTasksDto>.Forbidden("Authentication is required.");
        }

        var errors = _validator.Validate(query);
        if (errors.Count > 0)
        {
            return Result<DashboardTasksDto>.ValidationFailure(errors);
        }

        var filter = new TaskQueryFilter(
            ScopedUserId: _currentUser.UserId,
            IsAdmin: _currentUser.IsAdmin,
            Search: query.Search,
            Status: query.Status,
            Priority: query.Priority,
            AssigneeUserId: _currentUser.IsAdmin ? query.AssigneeUserId : null,
            Page: query.Page,
            PageSize: query.PageSize);

        var todayUtc = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var pagedTasks = await _taskStore.GetPagedAsync(filter, cancellationToken);
        var kpiSummary = await _taskStore.GetKpiSummaryAsync(_currentUser.UserId, _currentUser.IsAdmin, todayUtc, cancellationToken);

        var referencedUserIds = pagedTasks.Items
            .SelectMany(t => new[] { t.CreatedByUserId, t.AssignedToUserId })
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct()
            .ToList();

        var usersById = await _userService.GetUsersByIdsAsync(referencedUserIds, cancellationToken);

        var dtos = pagedTasks.Items
            .Select(t => ToDto(t, usersById, _currentUser.UserId, todayUtc))
            .ToList();

        var result = new DashboardTasksDto(
            new PagedResult<TaskSummaryDto>(dtos, pagedTasks.CurrentPage, pagedTasks.PageSize, pagedTasks.TotalItems),
            new DashboardKpiDto(
                kpiSummary.Total,
                kpiSummary.ToDo,
                kpiSummary.InProgress,
                kpiSummary.Done,
                kpiSummary.Overdue,
                kpiSummary.ActiveAssigneesInProgress));

        return Result<DashboardTasksDto>.Success(result);
    }

    private static TaskSummaryDto ToDto(
        TaskItem task,
        IReadOnlyDictionary<string, AppUserSummary> usersById,
        string currentUserId,
        DateOnly todayUtc)
    {
        var assigneeName = "Unassigned";
        if (!string.IsNullOrWhiteSpace(task.AssignedToUserId) && usersById.TryGetValue(task.AssignedToUserId, out var assignee))
        {
            assigneeName = assignee.FullName;
        }

        var creatorName = usersById.TryGetValue(task.CreatedByUserId, out var creator)
            ? creator.FullName
            : "Unknown";

        return new TaskSummaryDto(
            task.Code,
            task.Title,
            task.Category,
            task.Priority,
            task.Status,
            task.AssignedToUserId,
            assigneeName,
            BuildInitials(assigneeName),
            task.CreatedByUserId,
            creatorName,
            task.CreatedByUserId == currentUserId,
            task.AssignedToUserId == currentUserId,
            task.Deadline,
            task.ComputeOverdueDays(todayUtc),
            task.ConcurrencyStamp);
    }

    private static string BuildInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "??";
        if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
