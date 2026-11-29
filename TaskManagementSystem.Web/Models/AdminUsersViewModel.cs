namespace TaskManagementSystem.Web.Models;

public sealed class AdminUsersViewModel : AppShellViewModel
{
    public string ViewState { get; init; } = "default"; // default | safeguard | loading | empty | error
    public int TotalUsers { get; init; }
    public int ActiveUsersCount { get; init; }
    public int ActiveAdminsCount { get; init; }
    public string ResultSummaryText { get; init; } = string.Empty;

    public string? Search { get; init; }
    public string RoleFilter { get; init; } = "all";
    public string StatusFilter { get; init; } = "all";
    public bool ShowSafeguardBanner { get; init; }
    public string? SuccessBanner { get; init; }

    public IReadOnlyList<AdminUserRowViewModel> Users { get; init; } = [];
}

public sealed class AdminUserRowViewModel
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Initials { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Role { get; init; } = "User";
    public bool IsActive { get; init; }
    public bool IsLastActiveAdmin { get; init; }
}
