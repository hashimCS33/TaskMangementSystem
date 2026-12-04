namespace TaskManagementSystem.Web.Models;

public abstract class AppShellViewModel
{
    public string PageTitle { get; init; } = "Dashboard";
    public string PageSubtitle { get; init; } = string.Empty;
    public string ActiveNav { get; init; } = "dashboard"; // dashboard | create | admin-users | none
    public bool ShowNewTaskButton { get; init; } = true;

    public string CurrentUserName { get; init; } = string.Empty;
    public string CurrentUserInitials { get; init; } = string.Empty;
    public string CurrentUserRoleLabel { get; init; } = string.Empty;
    public string CurrentUserRoleBadge { get; init; } = string.Empty;
    public bool IsAdmin { get; init; }
    public string ActiveRoleParam { get; init; } = "admin";
    public string SidebarBadgeText { get; init; } = "—";
}
