using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Application.Features.AdminUsers.GetUsers;

public sealed class GetUsersHandler
{
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly GetUsersValidator _validator;

    public GetUsersHandler(
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        GetUsersValidator validator)
    {
        _userService = userService;
        _currentUser = currentUser;
        _validator = validator;
    }

    public async Task<Result<AdminUsersDirectoryDto>> HandleAsync(
        GetUsersQuery query,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.IsAdmin)
        {
            return Result<AdminUsersDirectoryDto>.Forbidden();
        }

        var errors = _validator.Validate(query);
        if (errors.Count > 0)
        {
            return Result<AdminUsersDirectoryDto>.ValidationFailure(errors);
        }

        var allUsers = await _userService.GetAllUsersAsync(cancellationToken);
        var activeAdmins = allUsers.Count(u => u.Role == "Admin" && u.IsActive);

        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();
        var roleFilter = query.RoleFilter is "Admin" or "User" ? query.RoleFilter : null;
        var statusFilter = query.StatusFilter is "Active" or "Deactivated" ? query.StatusFilter : null;

        var filtered = allUsers
            .Where(u =>
            {
                if (search is not null
                    && !u.FullName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    && !u.Email.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (roleFilter is not null && !string.Equals(u.Role, roleFilter, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (statusFilter == "Active" && !u.IsActive) return false;
                if (statusFilter == "Deactivated" && u.IsActive) return false;
                return true;
            })
            .Select(u => ToDto(u, activeAdmins))
            .ToList();

        var dto = new AdminUsersDirectoryDto(
            TotalUsers: allUsers.Count,
            ActiveUsersCount: allUsers.Count(u => u.IsActive),
            ActiveAdminsCount: activeAdmins,
            Users: filtered);

        return Result<AdminUsersDirectoryDto>.Success(dto);
    }

    private static AdminUserItemDto ToDto(AppUserSummary user, int activeAdmins)
    {
        var isLastAdmin = user.Role == "Admin" && user.IsActive && activeAdmins <= 1;
        return new AdminUserItemDto(
            user.Id,
            user.FullName,
            BuildInitials(user.FullName),
            user.Email,
            user.Role,
            user.IsActive,
            isLastAdmin);
    }

    private static string BuildInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "??";
        if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
