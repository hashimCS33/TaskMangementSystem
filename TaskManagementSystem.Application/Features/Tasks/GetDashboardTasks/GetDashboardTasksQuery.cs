using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Features.Tasks.GetDashboardTasks;

public sealed record GetDashboardTasksQuery(
    string? Search,
    TaskItemStatus? Status,
    TaskPriority? Priority,
    string? AssigneeUserId,
    int Page = 1,
    int PageSize = 10);

public sealed record TaskSummaryDto(
    string Code,
    string Title,
    string Category,
    TaskPriority Priority,
    TaskItemStatus Status,
    string? AssigneeUserId,
    string AssigneeName,
    string AssigneeInitials,
    string CreatedByUserId,
    string CreatedByName,
    bool IsCreatedByCurrentUser,
    bool IsAssignedToCurrentUser,
    DateOnly? Deadline,
    int OverdueDays,
    Guid ConcurrencyStamp);

public sealed record DashboardKpiDto(
    int Total,
    int ToDo,
    int InProgress,
    int Done,
    int Overdue,
    int ActiveAssigneesInProgress);

public sealed record DashboardTasksDto(
    PagedResult<TaskSummaryDto> Page,
    DashboardKpiDto Kpi);
