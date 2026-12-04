using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Interfaces;

public sealed record TaskQueryFilter(
    string? ScopedUserId,
    bool IsAdmin,
    string? Search,
    TaskItemStatus? Status,
    TaskPriority? Priority,
    string? AssigneeUserId,
    int Page,
    int PageSize);

public sealed record TaskKpiSummary(
    int Total,
    int ToDo,
    int InProgress,
    int Done,
    int Overdue,
    int ActiveAssigneesInProgress);

public interface ITaskStore
{
    Task<PagedResult<TaskItem>> GetPagedAsync(TaskQueryFilter filter, CancellationToken cancellationToken = default);
    Task<TaskKpiSummary> GetKpiSummaryAsync(string? scopedUserId, bool isAdmin, DateOnly todayUtc, CancellationToken cancellationToken = default);
    Task<int> GetScopedCountAsync(string? scopedUserId, bool isAdmin, CancellationToken cancellationToken = default);
    Task<TaskItem?> GetByCodeAsNoTrackingAsync(string code, CancellationToken cancellationToken = default);
    Task<TaskItem?> GetByCodeForUpdateAsync(string code, CancellationToken cancellationToken = default);
    Task<string> GenerateNextCodeAsync(CancellationToken cancellationToken = default);
    void Add(TaskItem task);
    void Remove(TaskItem task);
    Task<Result> SaveChangesWithConcurrencyAsync(TaskItem? trackedEntity, Guid? expectedConcurrencyStamp, CancellationToken cancellationToken = default);
}
