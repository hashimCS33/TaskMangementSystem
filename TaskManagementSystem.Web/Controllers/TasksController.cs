using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Features.Tasks.AssignTask;
using TaskManagementSystem.Application.Features.Tasks.CreateTask;
using TaskManagementSystem.Application.Features.Tasks.DeleteTask;
using TaskManagementSystem.Application.Features.Tasks.GetTaskById;
using TaskManagementSystem.Application.Features.Tasks.UpdateTask;
using TaskManagementSystem.Application.Features.Tasks.UpdateTaskStatus;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Enums;
using TaskManagementSystem.Web.Models;

namespace TaskManagementSystem.Web.Controllers;

[Authorize]
public sealed class TasksController : Controller
{
    private readonly CreateTaskHandler _createTask;
    private readonly GetTaskByIdHandler _getTaskById;
    private readonly UpdateTaskHandler _updateTask;
    private readonly UpdateTaskStatusHandler _updateTaskStatus;
    private readonly AssignTaskHandler _assignTask;
    private readonly DeleteTaskHandler _deleteTask;
    private readonly IIdentityUserService _userService;
    private readonly ITaskStore _taskStore;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _timeProvider;

    public TasksController(
        CreateTaskHandler createTask,
        GetTaskByIdHandler getTaskById,
        UpdateTaskHandler updateTask,
        UpdateTaskStatusHandler updateTaskStatus,
        AssignTaskHandler assignTask,
        DeleteTaskHandler deleteTask,
        IIdentityUserService userService,
        ITaskStore taskStore,
        ICurrentUserService currentUser,
        TimeProvider timeProvider)
    {
        _createTask = createTask;
        _getTaskById = getTaskById;
        _updateTask = updateTask;
        _updateTaskStatus = updateTaskStatus;
        _assignTask = assignTask;
        _deleteTask = deleteTask;
        _userService = userService;
        _taskStore = taskStore;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var model = await BuildFormShellAsync(isEdit: false, code: null, cancellationToken);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        [Bind("Title,Description,Priority,Status,Deadline,AssigneeId")] TaskFormViewModel input,
        CancellationToken cancellationToken)
    {
        var command = new CreateTaskCommand(
            input.Title,
            input.Description,
            ParsePriority(input.Priority),
            ParseStatus(input.Status),
            input.Deadline,
            _currentUser.IsAdmin ? input.AssigneeId : null);

        var result = await _createTask.HandleAsync(command, cancellationToken);
        if (result.IsSuccess)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        if (result.ErrorType == ResultErrorType.Forbidden)
        {
            return Forbid();
        }

        ApplyValidationErrors(result.ValidationErrors, result.ErrorMessage);
        Response.StatusCode = StatusCodes.Status400BadRequest;
        var shell = await BuildFormShellAsync(isEdit: false, code: null, cancellationToken);
        CopyInputFields(shell, input);
        return View(shell);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string id, CancellationToken cancellationToken)
    {
        var result = await _getTaskById.HandleAsync(new GetTaskByIdQuery(id), cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            return MapError(result.ErrorType);
        }

        var dto = result.Value;
        var model = await BuildFormShellAsync(isEdit: true, code: dto.Code, cancellationToken);
        model.Title = dto.Title;
        model.Description = dto.Description;
        model.Priority = dto.Priority.ToString();
        model.Status = FormatStatus(dto.Status);
        model.Deadline = dto.Deadline;
        model.AssigneeId = dto.AssigneeUserId;
        model.ConcurrencyStamp = dto.ConcurrencyStamp;

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        string id,
        [Bind("Title,Description,Priority,Status,Deadline,AssigneeId,ConcurrencyStamp")] TaskFormViewModel input,
        CancellationToken cancellationToken)
    {
        var command = new UpdateTaskCommand(
            id,
            input.Title,
            input.Description,
            ParsePriority(input.Priority),
            ParseStatus(input.Status),
            input.Deadline,
            _currentUser.IsAdmin ? input.AssigneeId : null,
            input.ConcurrencyStamp);

        var result = await _updateTask.HandleAsync(command, cancellationToken);
        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Details), new { id, updated = "saved" });
        }

        if (result.ErrorType is ResultErrorType.Forbidden or ResultErrorType.NotFound)
        {
            return MapError(result.ErrorType);
        }

        var shell = await BuildFormShellAsync(isEdit: true, code: id, cancellationToken);
        CopyInputFields(shell, input);
        shell.ConcurrencyStamp = input.ConcurrencyStamp;

        if (result.ErrorType == ResultErrorType.Conflict)
        {
            shell.ConflictError = result.ErrorMessage;
        }
        else
        {
            ApplyValidationErrors(result.ValidationErrors, result.ErrorMessage);
            Response.StatusCode = StatusCodes.Status400BadRequest;
        }

        return View(shell);
    }

    [HttpGet]
    public async Task<IActionResult> Details(string id, string? updated = null, string? conflict = null, CancellationToken cancellationToken = default)
    {
        var result = await _getTaskById.HandleAsync(new GetTaskByIdQuery(id), cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            return MapError(result.ErrorType);
        }

        var dto = result.Value;
        var currentUserSummary = !string.IsNullOrWhiteSpace(_currentUser.UserId)
            ? await _userService.GetUserByIdAsync(_currentUser.UserId, cancellationToken)
            : null;
        var activeUsers = _currentUser.IsAdmin
            ? await _userService.GetActiveUsersAsync(cancellationToken)
            : [];
        var todayUtc = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var kpi = await _taskStore.GetKpiSummaryAsync(_currentUser.UserId, _currentUser.IsAdmin, todayUtc, cancellationToken);

        var fullName = currentUserSummary?.FullName ?? User.Identity?.Name ?? "User";
        var isAdmin = _currentUser.IsAdmin;

        var model = new TaskDetailsViewModel
        {
            PageTitle = $"Task {dto.Code}",
            PageSubtitle = "Operational details, status updates, and assignment",
            ActiveNav = "none",
            ShowNewTaskButton = true,
            CurrentUserName = fullName,
            CurrentUserInitials = BuildInitials(fullName),
            CurrentUserRoleLabel = isAdmin ? "Workspace Admin" : "Standard User",
            CurrentUserRoleBadge = isAdmin ? "Admin" : "User",
            IsAdmin = isAdmin,
            SidebarBadgeText = kpi.Total.ToString(),
            Code = dto.Code,
            Title = dto.Title,
            Description = dto.Description ?? "No description provided.",
            Category = dto.Category,
            Priority = dto.Priority.ToString(),
            Status = FormatStatus(dto.Status),
            AssigneeId = dto.AssigneeUserId,
            AssigneeName = dto.AssigneeName,
            AssigneeInitials = dto.AssigneeInitials,
            CreatedByName = dto.CreatedByName,
            CreatedByRole = dto.CreatedByRole,
            ShowCreatedByYouBadge = dto.IsCreatedByCurrentUser && !dto.IsAssignedToCurrentUser,
            CreatedDateDisplay = dto.CreatedAtUtc.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
            DeadlineDisplay = dto.Deadline is null
                ? "No deadline"
                : dto.Deadline.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
            IsOverdue = dto.OverdueDays > 0,
            OverdueLabel = dto.OverdueDays > 0 ? $"Overdue ({dto.OverdueDays}d)" : null,
            ConcurrencyStamp = dto.ConcurrencyStamp,
            StatusMessage = updated switch
            {
                "saved" => $"Task {dto.Code} changes saved.",
                "status" => $"Task {dto.Code} status updated to {FormatStatus(dto.Status)}.",
                "assigned" => $"Task {dto.Code} assignment updated.",
                _ => null
            },
            ConflictError = conflict == "true"
                ? "This task was modified by another user. The latest version has been loaded."
                : null,
            ActiveUsers = activeUsers
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(string id, string status, Guid concurrencyStamp, CancellationToken cancellationToken)
    {
        var result = await _updateTaskStatus.HandleAsync(
            new UpdateTaskStatusCommand(id, ParseStatus(status), concurrencyStamp),
            cancellationToken);

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Details), new { id, updated = "status" });
        }

        if (result.ErrorType == ResultErrorType.Conflict)
        {
            return RedirectToAction(nameof(Details), new { id, conflict = "true" });
        }

        return MapError(result.ErrorType);
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reassign(string id, string assigneeId, Guid concurrencyStamp, CancellationToken cancellationToken)
    {
        var result = await _assignTask.HandleAsync(
            new AssignTaskCommand(id, assigneeId, concurrencyStamp),
            cancellationToken);

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Details), new { id, updated = "assigned" });
        }

        if (result.ErrorType == ResultErrorType.Conflict)
        {
            return RedirectToAction(nameof(Details), new { id, conflict = "true" });
        }

        return MapError(result.ErrorType);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        var result = await _deleteTask.HandleAsync(new DeleteTaskCommand(id), cancellationToken);
        if (result.IsSuccess)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        return MapError(result.ErrorType);
    }

    private async Task<TaskFormViewModel> BuildFormShellAsync(bool isEdit, string? code, CancellationToken cancellationToken)
    {
        var currentUserSummary = !string.IsNullOrWhiteSpace(_currentUser.UserId)
            ? await _userService.GetUserByIdAsync(_currentUser.UserId, cancellationToken)
            : null;
        var activeUsers = _currentUser.IsAdmin
            ? await _userService.GetActiveUsersAsync(cancellationToken)
            : [];
        var todayUtc = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var kpi = await _taskStore.GetKpiSummaryAsync(_currentUser.UserId, _currentUser.IsAdmin, todayUtc, cancellationToken);

        var fullName = currentUserSummary?.FullName ?? User.Identity?.Name ?? "User";
        var isAdmin = _currentUser.IsAdmin;

        return new TaskFormViewModel
        {
            IsEdit = isEdit,
            Code = code,
            PageTitle = isEdit ? $"Edit {code}" : "Create Task",
            PageSubtitle = isEdit
                ? "Update task details, priority, status, deadline, or assignment"
                : "Add a tracked work item to the workspace queue",
            ActiveNav = isEdit ? "none" : "create",
            ShowNewTaskButton = false,
            CurrentUserName = fullName,
            CurrentUserInitials = BuildInitials(fullName),
            CurrentUserRoleLabel = isAdmin ? "Workspace Admin" : "Standard User",
            CurrentUserRoleBadge = isAdmin ? "Admin" : "User",
            IsAdmin = isAdmin,
            SidebarBadgeText = kpi.Total.ToString(),
            AssigneeId = _currentUser.UserId,
            ActiveUsers = activeUsers
        };
    }

    private IActionResult MapError(ResultErrorType errorType) => errorType switch
    {
        ResultErrorType.Forbidden => Forbid(),
        ResultErrorType.NotFound => NotFound(),
        _ => BadRequest()
    };

    private void ApplyValidationErrors(IReadOnlyDictionary<string, string[]> errors, string? fallback)
    {
        foreach (var pair in errors)
        {
            foreach (var msg in pair.Value)
            {
                ModelState.AddModelError(pair.Key, msg);
            }
        }

        if (errors.Count == 0 && !string.IsNullOrWhiteSpace(fallback))
        {
            ModelState.AddModelError(string.Empty, fallback);
        }
    }

    private static void CopyInputFields(TaskFormViewModel target, TaskFormViewModel input)
    {
        target.Title = input.Title;
        target.Description = input.Description;
        target.Priority = input.Priority;
        target.Status = input.Status;
        target.Deadline = input.Deadline;
        target.AssigneeId = input.AssigneeId;
    }

    private static TaskItemStatus ParseStatus(string? value) => value?.Trim() switch
    {
        "To Do" or "ToDo" => TaskItemStatus.ToDo,
        "In Progress" or "InProgress" => TaskItemStatus.InProgress,
        "Done" => TaskItemStatus.Done,
        _ => (TaskItemStatus)(-1)
    };

    private static TaskPriority ParsePriority(string? value) => value?.Trim() switch
    {
        "Low" => TaskPriority.Low,
        "Medium" => TaskPriority.Medium,
        "High" => TaskPriority.High,
        "Critical" => TaskPriority.Critical,
        _ => (TaskPriority)(-1)
    };

    private static string FormatStatus(TaskItemStatus s) => s switch
    {
        TaskItemStatus.InProgress => "In Progress",
        TaskItemStatus.Done => "Done",
        _ => "To Do"
    };

    private static string BuildInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "??";
        if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
