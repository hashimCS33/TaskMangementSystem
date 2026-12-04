namespace TaskManagementSystem.Application.Features.AdminUsers.UpdateUserRole;

public sealed record UpdateUserRoleCommand(
    string TargetUserId,
    string NewRole);
