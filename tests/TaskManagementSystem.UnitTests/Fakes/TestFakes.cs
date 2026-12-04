using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.UnitTests.Fakes;

public sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;
}

public sealed class FakeCurrentUserService : ICurrentUserService
{
    public string? UserId { get; set; }
    public string? FullName { get; set; }
    public bool IsAuthenticated { get; set; } = true;
    public bool IsAdmin { get; set; }
}

public sealed class FakeTaskStore : ITaskStore
{
    public List<TaskItem> Tasks { get; } = [];
    public int NextCodeNumber { get; set; } = 1001;

    public Task<PagedResult<TaskItem>> GetPagedAsync(TaskQueryFilter filter, CancellationToken cancellationToken = default)
    {
        IEnumerable<TaskItem> query = Tasks;

        if (!filter.IsAdmin)
        {
            query = query.Where(t => t.AssignedToUserId == filter.ScopedUserId || t.CreatedByUserId == filter.ScopedUserId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(t =>
                t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Code.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(t => t.Status == filter.Status.Value);
        }

        if (filter.Priority.HasValue)
        {
            query = query.Where(t => t.Priority == filter.Priority.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.AssigneeUserId))
        {
            query = query.Where(t => t.AssignedToUserId == filter.AssigneeUserId);
        }

        var list = query.ToList();
        var items = list.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToList();
        return Task.FromResult(new PagedResult<TaskItem>(items, filter.Page, filter.PageSize, list.Count));
    }

    public Task<TaskKpiSummary> GetKpiSummaryAsync(string? scopedUserId, bool isAdmin, DateOnly todayUtc, CancellationToken cancellationToken = default)
    {
        var scoped = isAdmin
            ? Tasks
            : Tasks.Where(t => t.AssignedToUserId == scopedUserId || t.CreatedByUserId == scopedUserId).ToList();

        var summary = new TaskKpiSummary(
            Total: scoped.Count,
            ToDo: scoped.Count(t => t.Status == TaskItemStatus.ToDo),
            InProgress: scoped.Count(t => t.Status == TaskItemStatus.InProgress),
            Done: scoped.Count(t => t.Status == TaskItemStatus.Done),
            Overdue: scoped.Count(t => t.ComputeOverdueDays(todayUtc) > 0),
            ActiveAssigneesInProgress: scoped
                .Where(t => t.Status == TaskItemStatus.InProgress && !string.IsNullOrWhiteSpace(t.AssignedToUserId))
                .Select(t => t.AssignedToUserId)
                .Distinct()
                .Count());

        return Task.FromResult(summary);
    }

    public Task<int> GetScopedCountAsync(string? scopedUserId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var count = isAdmin
            ? Tasks.Count
            : Tasks.Count(t => t.AssignedToUserId == scopedUserId || t.CreatedByUserId == scopedUserId);
        return Task.FromResult(count);
    }

    public Task<TaskItem?> GetByCodeAsNoTrackingAsync(string code, CancellationToken cancellationToken = default)
    {
        var task = Tasks.FirstOrDefault(t => string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(task);
    }

    public Task<TaskItem?> GetByCodeForUpdateAsync(string code, CancellationToken cancellationToken = default)
    {
        var task = Tasks.FirstOrDefault(t => string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(task);
    }

    public Task<string> GenerateNextCodeAsync(CancellationToken cancellationToken = default)
    {
        var code = $"TSK-{NextCodeNumber++}";
        return Task.FromResult(code);
    }

    public void Add(TaskItem task) => Tasks.Add(task);

    public void Remove(TaskItem task) => Tasks.Remove(task);

    public Task<Result> SaveChangesWithConcurrencyAsync(
        TaskItem? trackedEntity,
        Guid? expectedConcurrencyStamp,
        CancellationToken cancellationToken = default)
    {
        if (trackedEntity is not null && expectedConcurrencyStamp.HasValue)
        {
            if (trackedEntity.ConcurrencyStamp != expectedConcurrencyStamp.Value)
            {
                return Task.FromResult(Result.Conflict("Concurrency conflict."));
            }

            trackedEntity.RegenerateConcurrencyStamp();
        }

        return Task.FromResult(Result.Success());
    }
}

public sealed class FakeIdentityUserService : IIdentityUserService
{
    public List<AppUserSummary> Users { get; } = [];

    public Task<IReadOnlyList<AppUserSummary>> GetAllUsersAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<AppUserSummary>>(Users.ToList());

    public Task<IReadOnlyList<AppUserSummary>> GetActiveUsersAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<AppUserSummary>>(Users.Where(u => u.IsActive).ToList());

    public Task<IReadOnlyDictionary<string, AppUserSummary>> GetUsersByIdsAsync(
        IEnumerable<string> userIds,
        CancellationToken cancellationToken = default)
    {
        var set = userIds.ToHashSet(StringComparer.Ordinal);
        IReadOnlyDictionary<string, AppUserSummary> dict = Users
            .Where(u => set.Contains(u.Id))
            .ToDictionary(u => u.Id, StringComparer.Ordinal);
        return Task.FromResult(dict);
    }

    public Task<AppUserSummary?> GetUserByIdAsync(string userId, CancellationToken cancellationToken = default)
        => Task.FromResult(Users.FirstOrDefault(u => u.Id == userId));

    public Task<bool> IsActiveUserAsync(string userId, CancellationToken cancellationToken = default)
        => Task.FromResult(Users.Any(u => u.Id == userId && u.IsActive));

    public Task<Result> UpdateUserRoleAsync(string targetUserId, string newRole, CancellationToken cancellationToken = default)
    {
        var index = Users.FindIndex(u => u.Id == targetUserId);
        if (index < 0)
        {
            return Task.FromResult(Result.NotFound("User not found."));
        }

        var user = Users[index];
        if (user.Role == "Admin" && newRole == "User" && user.IsActive)
        {
            var activeAdmins = Users.Count(u => u.Role == "Admin" && u.IsActive);
            if (activeAdmins <= 1)
            {
                return Task.FromResult(Result.Conflict("Cannot demote the last active Admin."));
            }
        }

        Users[index] = user with { Role = newRole };
        return Task.FromResult(Result.Success());
    }

    public Task<Result<bool>> ToggleUserStatusAsync(string targetUserId, CancellationToken cancellationToken = default)
    {
        var index = Users.FindIndex(u => u.Id == targetUserId);
        if (index < 0)
        {
            return Task.FromResult(Result<bool>.NotFound("User not found."));
        }

        var user = Users[index];
        if (user.IsActive && user.Role == "Admin")
        {
            var activeAdmins = Users.Count(u => u.Role == "Admin" && u.IsActive);
            if (activeAdmins <= 1)
            {
                return Task.FromResult(Result<bool>.Conflict("Cannot deactivate the last active Admin."));
            }
        }

        var newStatus = !user.IsActive;
        Users[index] = user with { IsActive = newStatus };
        return Task.FromResult(Result<bool>.Success(newStatus));
    }
}
