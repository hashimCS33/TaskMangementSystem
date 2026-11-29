using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Features.Tasks.GetDashboardTasks;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Enums;
using TaskManagementSystem.Web.Models;

namespace TaskManagementSystem.Web.Controllers;

[Authorize]
public sealed class DashboardController : Controller
{
    private const int DefaultPageSize = 10;

    private readonly GetDashboardTasksHandler _getDashboardTasks;
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _timeProvider;

    public DashboardController(
        GetDashboardTasksHandler getDashboardTasks,
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        TimeProvider timeProvider)
    {
        _getDashboardTasks = getDashboardTasks;
        _userService = userService;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? search = null,
        string? status = null,
        string? priority = null,
        string? assignee = null,
        int page = 1,
        CancellationToken cancellationToken = default)
    {
        var parsedStatus = ParseStatus(status);
        var parsedPriority = ParsePriority(priority);
        var assigneeFilter = _currentUser.IsAdmin && !string.IsNullOrWhiteSpace(assignee) && assignee != "all"
            ? assignee.Trim()
            : null;

        var query = new GetDashboardTasksQuery(
            Search: string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            Status: parsedStatus,
            Priority: parsedPriority,
            AssigneeUserId: assigneeFilter,
            Page: Math.Max(1, page),
            PageSize: DefaultPageSize);

        var result = await _getDashboardTasks.HandleAsync(query, cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            return result.ErrorType == ResultErrorType.Validation ? BadRequest() : Forbid();
        }

        var data = result.Value;
        var activeAssignees = _currentUser.IsAdmin
            ? await _userService.GetActiveUsersAsync(cancellationToken)
            : [];

        var currentUserSummary = !string.IsNullOrWhiteSpace(_currentUser.UserId)
            ? activeAssignees.FirstOrDefault(u => u.Id == _currentUser.UserId)
                ?? await _userService.GetUserByIdAsync(_currentUser.UserId, cancellationToken)
            : null;

        var hasActiveFilters =
            !string.IsNullOrWhiteSpace(query.Search)
            || parsedStatus.HasValue
            || parsedPriority.HasValue
            || assigneeFilter is not null;

        var rows = data.Page.Items.Select(t => new TaskRowViewModel
        {
            Code = t.Code,
            Title = t.Title,
            Category = t.Category,
            Priority = FormatPriority(t.Priority),
            Status = FormatStatus(t.Status),
            AssigneeName = t.AssigneeName,
            AssigneeInitials = t.AssigneeInitials,
            CreatedByName = t.CreatedByName,
            IsCreatedByCurrentUser = t.IsCreatedByCurrentUser,
            IsAssignedToCurrentUser = t.IsAssignedToCurrentUser,
            DeadlineDisplay = t.Deadline is null
                ? "No deadline"
                : t.Deadline.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
            IsOverdue = t.OverdueDays > 0,
            OverdueLabel = t.OverdueDays > 0 ? $"Overdue ({t.OverdueDays}d)" : null
        }).ToList();

        var pagination = new PaginationViewModel
        {
            CurrentPage = data.Page.CurrentPage,
            PageSize = data.Page.PageSize,
            TotalItems = data.Page.TotalItems,
            Search = query.Search,
            Status = parsedStatus.HasValue ? FormatStatus(parsedStatus.Value) : "all",
            Priority = parsedPriority.HasValue ? FormatPriority(parsedPriority.Value) : "all",
            Assignee = assigneeFilter ?? "all"
        };

        var kpi = BuildKpi(data.Kpi);
        var fullName = currentUserSummary?.FullName ?? User.Identity?.Name ?? "User";
        var isAdmin = _currentUser.IsAdmin;

        var model = new DashboardViewModel
        {
            PageTitle = "Dashboard",
            PageSubtitle = isAdmin
                ? "All team tasks across active operational sprints"
                : "Tasks you created or are assigned to",
            ActiveNav = "dashboard",
            ShowNewTaskButton = true,
            WorkspaceScopeText = isAdmin
                ? "Scope: All Workspace Tasks (Admin View)"
                : "Scope: My Tasks (Created by or Assigned to You)",
            UpdatedTimestamp = $"Updated {_timeProvider.GetUtcNow().UtcDateTime.ToString("dd MMM yyyy · HH:mm", CultureInfo.InvariantCulture)} UTC",
            CurrentUserName = fullName,
            CurrentUserInitials = BuildInitials(fullName),
            CurrentUserRoleLabel = isAdmin ? "Workspace Admin" : "Standard User",
            CurrentUserRoleBadge = isAdmin ? "Admin" : "User",
            IsAdmin = isAdmin,
            ViewState = data.Page.TotalItems == 0 ? "empty" : "default",
            SidebarBadgeText = data.Kpi.Total.ToString(),
            ResultSummaryText = data.Page.TotalItems == 0
                ? $"Showing 0 of {data.Kpi.Total} tasks"
                : $"Showing {pagination.StartItem}–{pagination.EndItem} of {data.Page.TotalItems} tasks",
            TotalMatchingCount = data.Page.TotalItems,
            TotalScopedCount = data.Kpi.Total,
            Kpi = kpi,
            Filter = new DashboardFilterViewModel
            {
                Search = query.Search,
                Status = pagination.Status,
                Priority = pagination.Priority,
                Assignee = pagination.Assignee,
                HasActiveFilters = hasActiveFilters
            },
            Pagination = pagination,
            Tasks = rows,
            AvailableAssignees = activeAssignees
        };

        return View(model);
    }

    private static DashboardKpiViewModel BuildKpi(DashboardKpiDto kpi)
    {
        var total = kpi.Total;
        var doneRate = total == 0 ? 0 : (int)Math.Round(kpi.Done * 100.0 / total);

        return new DashboardKpiViewModel
        {
            IsEmpty = total == 0,
            TotalDisplay = total.ToString(),
            CompletionBadgeText = $"{doneRate}% Done",
            OverdueCount = kpi.Overdue,
            DonePercent = total == 0 ? 0 : Math.Round(kpi.Done * 100.0 / total, 1),
            InProgressPercent = total == 0 ? 0 : Math.Round(kpi.InProgress * 100.0 / total, 1),
            ToDoPercent = total == 0 ? 0 : Math.Round(kpi.ToDo * 100.0 / total, 1),
            DistributionAriaLabel = $"Task distribution: {kpi.Done} Done, {kpi.InProgress} In Progress, {kpi.ToDo} To Do",
            DoneLegendText = $"Done: {kpi.Done}",
            InProgressLegendText = $"In Progress: {kpi.InProgress}",
            ToDoLegendText = $"To Do: {kpi.ToDo}",
            InProgressDisplay = kpi.InProgress.ToString(),
            InProgressMeta = kpi.ActiveAssigneesInProgress == 1 ? "1 active assignee" : $"{kpi.ActiveAssigneesInProgress} active assignees",
            CompletedDisplay = kpi.Done.ToString(),
            CompletedMeta = kpi.Done == 0 ? "No completed tasks yet" : $"{kpi.Done} completed in scope",
            OverdueDisplay = kpi.Overdue.ToString(),
            OverdueMeta = kpi.Overdue == 0 ? "No overdue tasks" : "Past deadline · Not Done",
            IsOverdueNeutral = kpi.Overdue == 0
        };
    }

    private static TaskItemStatus? ParseStatus(string? value) => value?.Trim() switch
    {
        "To Do" or "ToDo" => TaskItemStatus.ToDo,
        "In Progress" or "InProgress" => TaskItemStatus.InProgress,
        "Done" => TaskItemStatus.Done,
        _ => null
    };

    private static TaskPriority? ParsePriority(string? value) => value?.Trim() switch
    {
        "Low" => TaskPriority.Low,
        "Medium" => TaskPriority.Medium,
        "High" => TaskPriority.High,
        "Critical" => TaskPriority.Critical,
        _ => null
    };

    private static string FormatStatus(TaskItemStatus s) => s switch
    {
        TaskItemStatus.InProgress => "In Progress",
        TaskItemStatus.Done => "Done",
        _ => "To Do"
    };

    private static string FormatPriority(TaskPriority p) => p.ToString();

    private static string BuildInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "??";
        if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
