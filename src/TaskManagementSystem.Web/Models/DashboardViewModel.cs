using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Web.Models;

public sealed class DashboardViewModel : AppShellViewModel
{
    public string WorkspaceScopeText { get; init; } = string.Empty;
    public string UpdatedTimestamp { get; init; } = "Updated 29 Nov 2026 · 09:42";
    public string ViewState { get; init; } = "default";

    public string ResultSummaryText { get; init; } = string.Empty;
    public int TotalMatchingCount { get; init; }
    public int TotalScopedCount { get; init; }

    public DashboardKpiViewModel Kpi { get; init; } = new();
    public DashboardFilterViewModel Filter { get; init; } = new();
    public PaginationViewModel Pagination { get; init; } = new();
    public IReadOnlyList<TaskRowViewModel> Tasks { get; init; } = [];
    public IReadOnlyList<AppUserSummary> AvailableAssignees { get; init; } = [];
}

public sealed class PaginationViewModel
{
    public int CurrentPage { get; init; } = 1;
    public int PageSize { get; init; } = 10;
    public int TotalItems { get; init; }
    public int TotalPages => TotalItems <= 0 ? 1 : (int)Math.Ceiling(TotalItems / (double)PageSize);
    public bool ShowPagination => TotalPages > 1;
    public int StartItem => TotalItems == 0 ? 0 : ((CurrentPage - 1) * PageSize) + 1;
    public int EndItem => TotalItems == 0 ? 0 : Math.Min(CurrentPage * PageSize, TotalItems);

    public string RoleParam { get; init; } = "admin";
    public string? Search { get; init; }
    public string Status { get; init; } = "all";
    public string Priority { get; init; } = "all";
    public string Assignee { get; init; } = "all";
}

public sealed class DashboardKpiViewModel
{
    public bool IsLoading { get; init; }
    public bool IsError { get; init; }
    public bool IsEmpty { get; init; }

    public string TotalDisplay { get; init; } = "0";
    public string CompletionBadgeText { get; init; } = "0% Done";
    public bool UseNeutralCompletionBadge { get; init; }

    public int OverdueCount { get; init; }
    public bool ShowOverduePill => !IsLoading && !IsError && !IsEmpty && OverdueCount > 0;
    public string OverduePillText => $"{OverdueCount} Overdue";

    public double DonePercent { get; init; }
    public double InProgressPercent { get; init; }
    public double ToDoPercent { get; init; }
    public string DistributionAriaLabel { get; init; } = "Task distribution";

    public string DoneLegendText { get; init; } = "Done: 0";
    public string InProgressLegendText { get; init; } = "In Progress: 0";
    public string ToDoLegendText { get; init; } = "To Do: 0";

    public string InProgressDisplay { get; init; } = "0";
    public string InProgressMeta { get; init; } = string.Empty;

    public string CompletedDisplay { get; init; } = "0";
    public string CompletedMeta { get; init; } = string.Empty;

    public string OverdueDisplay { get; init; } = "0";
    public string OverdueMeta { get; init; } = string.Empty;
    public bool IsOverdueNeutral { get; init; }
}

public sealed class DashboardFilterViewModel
{
    public string? Search { get; init; }
    public string Status { get; init; } = "all";
    public string Priority { get; init; } = "all";
    public string Assignee { get; init; } = "all";
    public bool HasActiveFilters { get; init; }
}

public sealed class TaskRowViewModel
{
    public string Code { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string AssigneeName { get; init; } = string.Empty;
    public string AssigneeInitials { get; init; } = string.Empty;
    public string CreatedByName { get; init; } = string.Empty;
    public bool IsCreatedByCurrentUser { get; init; }
    public bool IsAssignedToCurrentUser { get; init; }
    public bool ShowCreatedByYouBadge => IsCreatedByCurrentUser && !IsAssignedToCurrentUser;

    public string DeadlineDisplay { get; init; } = string.Empty;
    public string MobileDeadlineDisplay =>
        string.Equals(DeadlineDisplay, "No deadline", StringComparison.OrdinalIgnoreCase)
            ? "No deadline"
            : $"Due {DeadlineDisplay}";

    public bool IsOverdue { get; init; }
    public string? OverdueLabel { get; init; }
}
