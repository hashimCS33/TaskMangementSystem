using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Features.AdminUsers.GetUsers;
using TaskManagementSystem.Application.Features.AdminUsers.ToggleUserStatus;
using TaskManagementSystem.Application.Features.AdminUsers.UpdateUserRole;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Web.Models;

namespace TaskManagementSystem.Web.Controllers;

[Authorize(Roles = "Admin")]
public sealed class AdminUsersController : Controller
{
    private readonly GetUsersHandler _getUsers;
    private readonly UpdateUserRoleHandler _updateUserRole;
    private readonly ToggleUserStatusHandler _toggleUserStatus;
    private readonly IIdentityUserService _userService;
    private readonly ITaskStore _taskStore;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AdminUsersController> _logger;

    public AdminUsersController(
        GetUsersHandler getUsers,
        UpdateUserRoleHandler updateUserRole,
        ToggleUserStatusHandler toggleUserStatus,
        IIdentityUserService userService,
        ITaskStore taskStore,
        ICurrentUserService currentUser,
        TimeProvider timeProvider,
        ILogger<AdminUsersController> logger)
    {
        _getUsers = getUsers;
        _updateUserRole = updateUserRole;
        _toggleUserStatus = toggleUserStatus;
        _userService = userService;
        _taskStore = taskStore;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    [HttpGet("/Admin/Users")]
    public async Task<IActionResult> Index(
        string? search = null,
        string? roleFilter = null,
        string? statusFilter = null,
        string? notice = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _getUsers.HandleAsync(new GetUsersQuery(search, roleFilter, statusFilter), cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            return result.ErrorType == ResultErrorType.Validation ? BadRequest() : Forbid();
        }

        var dto = result.Value;
        var scopedCount = await _taskStore.GetScopedCountAsync(_currentUser.UserId, isAdmin: true, cancellationToken);
        var fullName = !string.IsNullOrWhiteSpace(_currentUser.FullName)
            ? _currentUser.FullName
            : User.Identity?.Name ?? "Admin";

        var model = new AdminUsersViewModel
        {
            PageTitle = "User Management",
            PageSubtitle = "Manage Admin and User roles, account status, and Last-Admin governance",
            ActiveNav = "admin-users",
            ShowNewTaskButton = false,
            CurrentUserName = fullName,
            CurrentUserInitials = BuildInitials(fullName),
            CurrentUserRoleLabel = "Workspace Admin",
            CurrentUserRoleBadge = "Admin",
            IsAdmin = true,
            SidebarBadgeText = scopedCount.ToString(),
            ViewState = dto.Users.Count == 0 ? "empty" : "default",
            TotalUsers = dto.TotalUsers,
            ActiveUsersCount = dto.ActiveUsersCount,
            ActiveAdminsCount = dto.ActiveAdminsCount,
            ResultSummaryText = $"Showing {dto.Users.Count} of {dto.TotalUsers} users",
            Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            RoleFilter = roleFilter is "Admin" or "User" ? roleFilter : "all",
            StatusFilter = statusFilter is "Active" or "Deactivated" ? statusFilter : "all",
            ShowSafeguardBanner = notice == "safeguard",
            SuccessBanner = notice switch
            {
                "role" => "User role updated.",
                "status" => "User account status updated.",
                _ => null
            },
            Users = dto.Users.Select(u => new AdminUserRowViewModel
            {
                Id = u.Id,
                Name = u.FullName,
                Initials = u.Initials,
                Email = u.Email,
                Role = u.Role,
                IsActive = u.IsActive,
                IsLastActiveAdmin = u.IsLastActiveAdmin
            }).ToList()
        };

        return View(model);
    }

    [HttpPost("/Admin/Users/UpdateRole")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRole(string userId, string newRole, CancellationToken cancellationToken)
    {
        var result = await _updateUserRole.HandleAsync(new UpdateUserRoleCommand(userId, newRole), cancellationToken);
        if (result.IsSuccess)
        {
            _logger.LogInformation("SecurityEvent=AdminUserRoleUpdated ActorUserId={ActorUserId} TargetUserId={TargetUserId} NewRole={NewRole}", _currentUser.UserId, userId, newRole);
            return RedirectToAction(nameof(Index), new { notice = "role" });
        }

        if (result.ErrorType == ResultErrorType.Conflict)
        {
            _logger.LogWarning("SecurityEvent=LastAdminSafeguardBlocked Action=UpdateRole ActorUserId={ActorUserId} TargetUserId={TargetUserId}", _currentUser.UserId, userId);
            return RedirectToAction(nameof(Index), new { notice = "safeguard" });
        }

        return result.ErrorType switch
        {
            ResultErrorType.Forbidden => Forbid(),
            ResultErrorType.NotFound => NotFound(),
            _ => BadRequest()
        };
    }

    [HttpPost("/Admin/Users/ToggleStatus")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(string userId, CancellationToken cancellationToken)
    {
        var result = await _toggleUserStatus.HandleAsync(new ToggleUserStatusCommand(userId), cancellationToken);
        if (result.IsSuccess)
        {
            _logger.LogInformation("SecurityEvent=AdminUserStatusToggled ActorUserId={ActorUserId} TargetUserId={TargetUserId} IsActive={IsActive}", _currentUser.UserId, userId, result.Value);
            return RedirectToAction(nameof(Index), new { notice = "status" });
        }

        if (result.ErrorType == ResultErrorType.Conflict)
        {
            _logger.LogWarning("SecurityEvent=LastAdminSafeguardBlocked Action=ToggleStatus ActorUserId={ActorUserId} TargetUserId={TargetUserId}", _currentUser.UserId, userId);
            return RedirectToAction(nameof(Index), new { notice = "safeguard" });
        }

        return result.ErrorType switch
        {
            ResultErrorType.Forbidden => Forbid(),
            ResultErrorType.NotFound => NotFound(),
            _ => BadRequest()
        };
    }

    private static string BuildInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "??";
        if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
