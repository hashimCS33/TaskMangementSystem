namespace TaskManagementSystem.Application.Features.AdminUsers.GetUsers;

public sealed record GetUsersQuery(
    string? Search,
    string? RoleFilter,
    string? StatusFilter);

public sealed record AdminUserItemDto(
    string Id,
    string FullName,
    string Initials,
    string Email,
    string Role,
    bool IsActive,
    bool IsLastActiveAdmin);

public sealed record AdminUsersDirectoryDto(
    int TotalUsers,
    int ActiveUsersCount,
    int ActiveAdminsCount,
    IReadOnlyList<AdminUserItemDto> Users);
