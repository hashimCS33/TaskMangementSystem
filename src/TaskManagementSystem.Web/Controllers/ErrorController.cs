using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Web.Models;

namespace TaskManagementSystem.Web.Controllers;

public sealed class ErrorViewModel : AppShellViewModel
{
    public int StatusCodeNumber { get; init; }
    public string Heading { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed class ErrorController : Controller
{
    private readonly ICurrentUserService _currentUser;
    private readonly IIdentityUserService _userService;

    public ErrorController(ICurrentUserService currentUser, IIdentityUserService userService)
    {
        _currentUser = currentUser;
        _userService = userService;
    }

    [Route("/Error/403")]
    public async Task<IActionResult> AccessDenied(CancellationToken cancellationToken)
    {
        Response.StatusCode = 403;
        return View(await BuildModelAsync(403, cancellationToken));
    }

    [Route("/Error/500")]
    [Route("/Error/{statusCode:int}")]
    public async Task<IActionResult> ServerError(int statusCode = 500, CancellationToken cancellationToken = default)
    {
        if (statusCode == 403)
        {
            return await AccessDenied(cancellationToken);
        }

        var normalizedCode = statusCode is >= 400 and <= 599 ? statusCode : 500;
        Response.StatusCode = normalizedCode;
        return View(await BuildModelAsync(normalizedCode, cancellationToken));
    }

    private async Task<ErrorViewModel> BuildModelAsync(int code, CancellationToken cancellationToken)
    {
        var fullName = _currentUser.FullName;
        if (string.IsNullOrWhiteSpace(fullName) && _currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(_currentUser.UserId))
        {
            try
            {
                var userSummary = await _userService.GetUserByIdAsync(_currentUser.UserId, cancellationToken);
                fullName = userSummary?.FullName;
            }
            catch
            {
                // SEC-007: Never trigger a secondary exception if the database is unavailable during error rendering
                fullName = null;
            }
        }
        fullName ??= "Guest";
        var isAdmin = _currentUser.IsAdmin;

        return new ErrorViewModel
        {
            StatusCodeNumber = code,
            PageTitle = code == 403 ? "Access Denied" : code == 404 ? "Not Found" : "Unexpected Error",
            PageSubtitle = code == 403 ? "Authorization policy restriction" : "System notification",
            ActiveNav = "none",
            ShowNewTaskButton = false,
            CurrentUserName = fullName,
            CurrentUserInitials = BuildInitials(fullName),
            CurrentUserRoleLabel = isAdmin ? "Workspace Admin" : "Standard User",
            CurrentUserRoleBadge = isAdmin ? "Admin" : "User",
            IsAdmin = isAdmin,
            SidebarBadgeText = "—",
            Heading = code == 403 ? "403 — Access Denied" : code == 404 ? "404 — Resource Not Found" : "Something went wrong",
            Message = code == 403
                ? "You do not have permission to view or modify this resource. If you believe this is an error, contact your workspace administrator."
                : code == 404
                    ? "The requested resource could not be found."
                    : "An unexpected error occurred while processing your request. No data was lost."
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
