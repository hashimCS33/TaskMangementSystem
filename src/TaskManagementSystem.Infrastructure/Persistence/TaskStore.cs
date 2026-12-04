using Microsoft.EntityFrameworkCore;
using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Infrastructure.Persistence;

public sealed class TaskStore : ITaskStore
{
    private readonly AppDbContext _db;

    public TaskStore(AppDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<TaskItem>> GetPagedAsync(
        TaskQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        var query = ApplyScope(_db.Tasks.AsNoTracking(), filter.ScopedUserId, filter.IsAdmin);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(t =>
                t.Title.Contains(term)
                || t.Code.Contains(term)
                || (t.Description != null && t.Description.Contains(term)));
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(t => t.Status == filter.Status.Value);
        }

        if (filter.Priority.HasValue)
        {
            query = query.Where(t => t.Priority == filter.Priority.Value);
        }

        if (filter.IsAdmin && !string.IsNullOrWhiteSpace(filter.AssigneeUserId))
        {
            query = query.Where(t => t.AssignedToUserId == filter.AssigneeUserId);
        }

        var totalItems = await query.CountAsync(cancellationToken);
        var pageSize = Math.Clamp(filter.PageSize, 1, 25);
        var totalPages = totalItems <= 0 ? 1 : (int)Math.Ceiling(totalItems / (double)pageSize);
        var page = Math.Clamp(filter.Page, 1, totalPages);

        var items = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .ThenByDescending(t => t.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<TaskItem>(items, page, pageSize, totalItems);
    }

    public async Task<TaskKpiSummary> GetKpiSummaryAsync(
        string? scopedUserId,
        bool isAdmin,
        DateOnly todayUtc,
        CancellationToken cancellationToken = default)
    {
        var scoped = ApplyScope(_db.Tasks.AsNoTracking(), scopedUserId, isAdmin);

        // OPT-001: Push KPI aggregation to SQL Server in a single grouped query (keeps Dashboard <= 3 EF Core queries per NFR-PERF-02)
        var buckets = await scoped
            .GroupBy(t => new
            {
                t.Status,
                IsOverdue = t.Status != TaskItemStatus.Done && t.Deadline.HasValue && t.Deadline.Value < todayUtc,
                InProgressAssignee = t.Status == TaskItemStatus.InProgress ? t.AssignedToUserId : null
            })
            .Select(g => new
            {
                g.Key.Status,
                g.Key.IsOverdue,
                g.Key.InProgressAssignee,
                Count = g.Count()
            })
            .ToListAsync(cancellationToken);

        var total = 0;
        var toDo = 0;
        var inProgress = 0;
        var done = 0;
        var overdue = 0;
        var activeAssignees = new HashSet<string>(StringComparer.Ordinal);

        foreach (var b in buckets)
        {
            total += b.Count;
            if (b.Status == TaskItemStatus.ToDo) toDo += b.Count;
            else if (b.Status == TaskItemStatus.InProgress) inProgress += b.Count;
            else if (b.Status == TaskItemStatus.Done) done += b.Count;

            if (b.IsOverdue) overdue += b.Count;
            if (!string.IsNullOrEmpty(b.InProgressAssignee)) activeAssignees.Add(b.InProgressAssignee);
        }

        return new TaskKpiSummary(total, toDo, inProgress, done, overdue, activeAssignees.Count);
    }

    public Task<int> GetScopedCountAsync(
        string? scopedUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        return ApplyScope(_db.Tasks.AsNoTracking(), scopedUserId, isAdmin)
            .CountAsync(cancellationToken);
    }

    public Task<TaskItem?> GetByCodeAsNoTrackingAsync(string code, CancellationToken cancellationToken = default)
    {
        return _db.Tasks
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Code == code, cancellationToken);
    }

    public Task<TaskItem?> GetByCodeForUpdateAsync(string code, CancellationToken cancellationToken = default)
    {
        return _db.Tasks
            .FirstOrDefaultAsync(t => t.Code == code, cancellationToken);
    }

    public async Task<string> GenerateNextCodeAsync(CancellationToken cancellationToken = default)
    {
        if (_db.Database.IsSqlServer())
        {
            var nextValParam = new Microsoft.Data.SqlClient.SqlParameter("@nextVal", System.Data.SqlDbType.Int)
            {
                Direction = System.Data.ParameterDirection.Output
            };

            await _db.Database.ExecuteSqlRawAsync(
                "SET @nextVal = NEXT VALUE FOR [dbo].[TaskCodeSeq];",
                [nextValParam],
                cancellationToken);

            var nextValue = Convert.ToInt32(nextValParam.Value);
            return $"TSK-{nextValue}";
        }

        var maxId = await _db.Tasks
            .AsNoTracking()
            .Select(t => (int?)t.Id)
            .MaxAsync(cancellationToken) ?? 0;

        return $"TSK-{101 + maxId}";
    }

    public void Add(TaskItem task)
    {
        _db.Tasks.Add(task);
    }

    public void Remove(TaskItem task)
    {
        _db.Tasks.Remove(task);
    }

    public async Task<Result> SaveChangesWithConcurrencyAsync(
        TaskItem? trackedEntity,
        Guid? expectedConcurrencyStamp,
        CancellationToken cancellationToken = default)
    {
        if (trackedEntity is not null && expectedConcurrencyStamp.HasValue)
        {
            if (trackedEntity.ConcurrencyStamp != expectedConcurrencyStamp.Value)
            {
                return Result.Conflict("This task was modified by another user. Reload the page and try again.");
            }

            _db.Entry(trackedEntity).Property(t => t.ConcurrencyStamp).OriginalValue = expectedConcurrencyStamp.Value;
            trackedEntity.RegenerateConcurrencyStamp();
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Conflict("This task was modified by another user. Reload the page and try again.");
        }
    }

    private static IQueryable<TaskItem> ApplyScope(IQueryable<TaskItem> query, string? scopedUserId, bool isAdmin)
    {
        if (isAdmin)
        {
            return query;
        }

        if (string.IsNullOrWhiteSpace(scopedUserId))
        {
            return query.Where(_ => false);
        }

        return query.Where(t => t.CreatedByUserId == scopedUserId || t.AssignedToUserId == scopedUserId);
    }
}
