using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Infrastructure.Persistence;

namespace TaskManagementSystem.Infrastructure.Identity;

public sealed class IdentityUserService : IIdentityUserService
{
    public const string AdminRole = "Admin";
    public const string UserRole = "User";

    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public IdentityUserService(AppDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public async Task<IReadOnlyList<AppUserSummary>> GetAllUsersAsync(CancellationToken cancellationToken = default)
    {
        var users = await _db.Users
            .AsNoTracking()
            .OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName, u.Email, u.IsActive })
            .ToListAsync(cancellationToken);

        var roleMap = await GetPrimaryRoleMapAsync(filterUserIds: null, cancellationToken);

        return users
            .Select(u => new AppUserSummary(
                u.Id,
                u.FullName,
                u.Email ?? string.Empty,
                roleMap.GetValueOrDefault(u.Id, UserRole),
                u.IsActive))
            .ToList();
    }

    public async Task<IReadOnlyList<AppUserSummary>> GetActiveUsersAsync(CancellationToken cancellationToken = default)
    {
        // OPT-002: Filter IsActive in SQL and scope role lookup to active user IDs only
        var users = await _db.Users
            .AsNoTracking()
            .Where(u => u.IsActive)
            .OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName, u.Email, u.IsActive })
            .ToListAsync(cancellationToken);

        if (users.Count == 0)
        {
            return [];
        }

        var roleMap = await GetPrimaryRoleMapAsync(users.Select(u => u.Id).ToList(), cancellationToken);

        return users
            .Select(u => new AppUserSummary(
                u.Id,
                u.FullName,
                u.Email ?? string.Empty,
                roleMap.GetValueOrDefault(u.Id, UserRole),
                u.IsActive))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<string, AppUserSummary>> GetUsersByIdsAsync(
        IEnumerable<string> userIds,
        CancellationToken cancellationToken = default)
    {
        var idSet = userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (idSet.Count == 0)
        {
            return new Dictionary<string, AppUserSummary>();
        }

        var users = await _db.Users
            .AsNoTracking()
            .Where(u => idSet.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email, u.IsActive })
            .ToListAsync(cancellationToken);

        var roleMap = await GetPrimaryRoleMapAsync(idSet, cancellationToken);

        return users.ToDictionary(
            u => u.Id,
            u => new AppUserSummary(
                u.Id,
                u.FullName,
                u.Email ?? string.Empty,
                roleMap.GetValueOrDefault(u.Id, UserRole),
                u.IsActive));
    }

    public async Task<AppUserSummary?> GetUserByIdAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.FullName, u.Email, u.IsActive })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return null;
        }

        var roleMap = await GetPrimaryRoleMapAsync([user.Id], cancellationToken);
        return new AppUserSummary(
            user.Id,
            user.FullName,
            user.Email ?? string.Empty,
            roleMap.GetValueOrDefault(user.Id, UserRole),
            user.IsActive);
    }

    public Task<bool> IsActiveUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        return _db.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == userId && u.IsActive, cancellationToken);
    }

    public async Task<Result> UpdateUserRoleAsync(
        string targetUserId,
        string newRole,
        CancellationToken cancellationToken = default)
    {
        if (newRole is not (AdminRole or UserRole))
        {
            return Result.Failure("Role must be either Admin or User.");
        }

        var isolation = _db.Database.IsSqlServer() ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted;
        await using var transaction = await _db.Database.BeginTransactionAsync(isolation, cancellationToken);

        if (_db.Database.IsSqlServer())
        {
            // Serialize concurrent Admin role/status mutations on SQL Server to prevent deadlocks and guarantee Last-Active-Admin invariant
            var lockAcquired = await TryAcquireAdminGuardLockAsync(cancellationToken);
            if (!lockAcquired)
            {
                return Result.Conflict("Another administrative role or status change is in progress. Please try again.");
            }
        }

        var user = await _userManager.FindByIdAsync(targetUserId);
        if (user is null)
        {
            return Result.NotFound("User not found.");
        }

        var currentRoles = await _userManager.GetRolesAsync(user);
        var isCurrentlyAdmin = currentRoles.Contains(AdminRole);

        if (isCurrentlyAdmin && newRole == UserRole && user.IsActive)
        {
            var activeAdmins = await CountActiveAdminsAsync(cancellationToken);
            if (activeAdmins <= 1)
            {
                return Result.Conflict("Action blocked: Cannot demote or deactivate the last active Admin account. Assign another active Admin first.");
            }
        }

        if (currentRoles.Count > 0)
        {
            var removeResult = await _userManager.RemoveFromRolesAsync(user, currentRoles);
            if (!removeResult.Succeeded)
            {
                return Result.Failure(string.Join(" ", removeResult.Errors.Select(e => e.Description)));
            }
        }

        var addResult = await _userManager.AddToRoleAsync(user, newRole);
        if (!addResult.Succeeded)
        {
            return Result.Failure(string.Join(" ", addResult.Errors.Select(e => e.Description)));
        }

        // Rotate security stamp so role change takes effect immediately on the user's next HTTP request
        await _userManager.UpdateSecurityStampAsync(user);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success();
    }

    public async Task<Result<bool>> ToggleUserStatusAsync(
        string targetUserId,
        CancellationToken cancellationToken = default)
    {
        var isolation = _db.Database.IsSqlServer() ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted;
        await using var transaction = await _db.Database.BeginTransactionAsync(isolation, cancellationToken);

        if (_db.Database.IsSqlServer())
        {
            var lockAcquired = await TryAcquireAdminGuardLockAsync(cancellationToken);
            if (!lockAcquired)
            {
                return Result<bool>.Conflict("Another administrative role or status change is in progress. Please try again.");
            }
        }

        var user = await _userManager.FindByIdAsync(targetUserId);
        if (user is null)
        {
            return Result<bool>.NotFound("User not found.");
        }

        var isCurrentlyAdmin = await _userManager.IsInRoleAsync(user, AdminRole);
        if (user.IsActive && isCurrentlyAdmin)
        {
            var activeAdmins = await CountActiveAdminsAsync(cancellationToken);
            if (activeAdmins <= 1)
            {
                return Result<bool>.Conflict("Action blocked: Cannot demote or deactivate the last active Admin account. Assign another active Admin first.");
            }
        }

        user.IsActive = !user.IsActive;
        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            return Result<bool>.Failure(string.Join(" ", updateResult.Errors.Select(e => e.Description)));
        }

        // Rotate security stamp for immediate session invalidation on deactivation
        await _userManager.UpdateSecurityStampAsync(user);
        await transaction.CommitAsync(cancellationToken);

        return Result<bool>.Success(user.IsActive);
    }

    private async Task<int> CountActiveAdminsAsync(CancellationToken cancellationToken)
    {
        var adminRoleId = await _db.Roles
            .Where(r => r.Name == AdminRole)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (string.IsNullOrEmpty(adminRoleId))
        {
            return 0;
        }

        return await _db.Users
            .Where(u => u.IsActive && _db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == adminRoleId))
            .CountAsync(cancellationToken);
    }

    private async Task<Dictionary<string, string>> GetPrimaryRoleMapAsync(
        IReadOnlyCollection<string>? filterUserIds,
        CancellationToken cancellationToken)
    {
        var userRolesQuery = _db.UserRoles.AsNoTracking();
        if (filterUserIds is { Count: > 0 })
        {
            userRolesQuery = userRolesQuery.Where(ur => filterUserIds.Contains(ur.UserId));
        }

        var pairs = await (
            from ur in userRolesQuery
            join r in _db.Roles.AsNoTracking() on ur.RoleId equals r.Id
            select new { ur.UserId, RoleName = r.Name ?? UserRole }
        ).ToListAsync(cancellationToken);

        var map = new Dictionary<string, string>();
        foreach (var pair in pairs)
        {
            if (!map.ContainsKey(pair.UserId) || pair.RoleName == AdminRole)
            {
                map[pair.UserId] = pair.RoleName;
            }
        }

        return map;
    }

    private async Task<bool> TryAcquireAdminGuardLockAsync(CancellationToken cancellationToken)
    {
        var resultParam = new Microsoft.Data.SqlClient.SqlParameter("@result", SqlDbType.Int)
        {
            Direction = ParameterDirection.Output
        };

        await _db.Database.ExecuteSqlRawAsync(
            "EXEC @result = sp_getapplock @Resource = 'TaskFlow_AdminRoleGuard', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
            [resultParam],
            cancellationToken);

        return resultParam.Value is int code && code >= 0;
    }
}
