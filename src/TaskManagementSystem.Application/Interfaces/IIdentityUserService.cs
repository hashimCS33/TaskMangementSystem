using TaskManagementSystem.Application.Common;

namespace TaskManagementSystem.Application.Interfaces;

public sealed record AppUserSummary(
    string Id,
    string FullName,
    string Email,
    string Role,
    bool IsActive);

public interface IIdentityUserService
{
    Task<IReadOnlyList<AppUserSummary>> GetAllUsersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AppUserSummary>> GetActiveUsersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, AppUserSummary>> GetUsersByIdsAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default);
    Task<AppUserSummary?> GetUserByIdAsync(string userId, CancellationToken cancellationToken = default);
    Task<bool> IsActiveUserAsync(string userId, CancellationToken cancellationToken = default);
    Task<Result> UpdateUserRoleAsync(string targetUserId, string newRole, CancellationToken cancellationToken = default);
    Task<Result<bool>> ToggleUserStatusAsync(string targetUserId, CancellationToken cancellationToken = default);
}
