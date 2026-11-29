using System.ComponentModel.DataAnnotations;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Web.Models;

public sealed class TaskFormViewModel : AppShellViewModel
{
    public bool IsEdit { get; set; }
    public string? Code { get; set; }
    public string ViewState { get; set; } = "default";
    public Guid ConcurrencyStamp { get; set; }
    public string? ConflictError { get; set; }

    [Required(ErrorMessage = "Task title is required.")]
    [StringLength(200, ErrorMessage = "Task title must be 200 characters or fewer.")]
    public string Title { get; set; } = string.Empty;

    [StringLength(2000, ErrorMessage = "Description must be 2000 characters or fewer.")]
    public string? Description { get; set; }

    public string Priority { get; set; } = "Medium";
    public string Status { get; set; } = "To Do";
    public DateOnly? Deadline { get; set; }
    public string? AssigneeId { get; set; }

    public IReadOnlyList<AppUserSummary> ActiveUsers { get; set; } = [];
}

public sealed class TaskDetailsViewModel : AppShellViewModel
{
    public string ViewState { get; init; } = "default";
    public string Code { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? AssigneeId { get; init; }
    public string AssigneeName { get; init; } = string.Empty;
    public string AssigneeInitials { get; init; } = string.Empty;
    public string CreatedByName { get; init; } = string.Empty;
    public string CreatedByRole { get; init; } = string.Empty;
    public bool ShowCreatedByYouBadge { get; init; }
    public string CreatedDateDisplay { get; init; } = string.Empty;
    public string DeadlineDisplay { get; init; } = string.Empty;
    public bool IsOverdue { get; init; }
    public string? OverdueLabel { get; init; }
    public Guid ConcurrencyStamp { get; init; }
    public string? StatusMessage { get; init; }
    public string? ConflictError { get; init; }
    public IReadOnlyList<AppUserSummary> ActiveUsers { get; init; } = [];
}
