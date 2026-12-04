using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Features.Tasks.AssignTask;
using TaskManagementSystem.Application.Features.Tasks.CreateTask;
using TaskManagementSystem.Application.Features.Tasks.DeleteTask;
using TaskManagementSystem.Application.Features.Tasks.GetDashboardTasks;
using TaskManagementSystem.Application.Features.Tasks.GetTaskById;
using TaskManagementSystem.Application.Features.Tasks.UpdateTask;
using TaskManagementSystem.Application.Features.Tasks.UpdateTaskStatus;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Domain.Enums;
using TaskManagementSystem.UnitTests.Fakes;
using Xunit;

namespace TaskManagementSystem.UnitTests.Features;

public sealed class TaskSlicesTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static (FakeTaskStore Store, FakeIdentityUserService Users, FakeCurrentUserService CurrentUser, FixedTimeProvider Time) CreateFixture()
    {
        var store = new FakeTaskStore();
        var users = new FakeIdentityUserService();
        users.Users.AddRange([
            new AppUserSummary("admin-1", "Tariq Al-Mansoor", "admin@taskflow.io", "Admin", true),
            new AppUserSummary("user-1", "Nadia Hassan", "nadia@taskflow.io", "User", true),
            new AppUserSummary("user-2", "Omar Karim", "omar@taskflow.io", "User", true),
            new AppUserSummary("inactive-1", "Former Member", "former@taskflow.io", "User", false)
        ]);

        var currentUser = new FakeCurrentUserService { UserId = "user-1", IsAdmin = false, IsAuthenticated = true };
        var time = new FixedTimeProvider(FixedNow);
        return (store, users, currentUser, time);
    }

    // 1. CreateTask
    [Fact]
    public async Task CreateTask_StandardUser_SelfAssignsEvenIfAnotherAssigneeProvided()
    {
        var (store, users, currentUser, time) = CreateFixture();
        var handler = new CreateTaskHandler(store, users, currentUser, new CreateTaskValidator(time), time);

        var result = await handler.HandleAsync(new CreateTaskCommand(
            Title: "Prepare Q4 audit checklist",
            Description: "Review all controls.",
            Priority: TaskPriority.High,
            Status: TaskItemStatus.ToDo,
            Deadline: new DateOnly(2026, 12, 10),
            AssigneeUserId: "user-2")); // Attempted overposting

        Assert.True(result.IsSuccess);
        var created = Assert.Single(store.Tasks);
        Assert.Equal("user-1", created.CreatedByUserId);
        Assert.Equal("user-1", created.AssignedToUserId);
    }

    [Fact]
    public async Task CreateTask_RejectsPastDeadlineAndEmptyTitle()
    {
        var (store, users, currentUser, time) = CreateFixture();
        var handler = new CreateTaskHandler(store, users, currentUser, new CreateTaskValidator(time), time);

        var result = await handler.HandleAsync(new CreateTaskCommand(
            Title: "   ",
            Description: null,
            Priority: TaskPriority.Medium,
            Status: TaskItemStatus.ToDo,
            Deadline: new DateOnly(2026, 11, 20),
            AssigneeUserId: null));

        Assert.False(result.IsSuccess);
        Assert.Equal(ResultErrorType.Validation, result.ErrorType);
        Assert.True(result.ValidationErrors.ContainsKey("Title"));
        Assert.True(result.ValidationErrors.ContainsKey("Deadline"));
        Assert.Empty(store.Tasks);
    }

    [Fact]
    public async Task CreateTask_AdminAssigningInactiveUser_ReturnsValidationFailure()
    {
        var (store, users, currentUser, time) = CreateFixture();
        currentUser.UserId = "admin-1";
        currentUser.IsAdmin = true;
        var handler = new CreateTaskHandler(store, users, currentUser, new CreateTaskValidator(time), time);

        var result = await handler.HandleAsync(new CreateTaskCommand(
            Title: "Assign to deactivated account",
            Description: null,
            Priority: TaskPriority.Low,
            Status: TaskItemStatus.ToDo,
            Deadline: null,
            AssigneeUserId: "inactive-1"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ResultErrorType.Validation, result.ErrorType);
        Assert.True(result.ValidationErrors.ContainsKey("AssigneeId"));
    }

    // 2. GetDashboardTasks
    [Fact]
    public async Task GetDashboardTasks_StandardUserSeesOnlyScopedTasks_AdminSeesAll()
    {
        var (store, users, currentUser, time) = CreateFixture();
        store.Tasks.AddRange([
            new TaskItem { Code = "TSK-1", Title = "User1 Task", CreatedByUserId = "user-1", AssignedToUserId = "user-1", Status = TaskItemStatus.ToDo },
            new TaskItem { Code = "TSK-2", Title = "User2 Task", CreatedByUserId = "user-2", AssignedToUserId = "user-2", Status = TaskItemStatus.InProgress }
        ]);
        var handler = new GetDashboardTasksHandler(store, users, currentUser, new GetDashboardTasksValidator(), time);

        var userRes = await handler.HandleAsync(new GetDashboardTasksQuery(null, null, null, null, 1, 10));
        Assert.True(userRes.IsSuccess);
        Assert.Single(userRes.Value!.Page.Items);
        Assert.Equal("TSK-1", userRes.Value.Page.Items[0].Code);

        currentUser.UserId = "admin-1";
        currentUser.IsAdmin = true;
        var adminRes = await handler.HandleAsync(new GetDashboardTasksQuery(null, null, null, null, 1, 10));
        Assert.True(adminRes.IsSuccess);
        Assert.Equal(2, adminRes.Value!.Page.TotalItems);
    }

    [Fact]
    public void GetDashboardTasksValidator_RejectsInvalidPageAndPageSize()
    {
        var validator = new GetDashboardTasksValidator();
        var errors = validator.Validate(new GetDashboardTasksQuery(null, null, null, null, 0, 500));

        Assert.True(errors.ContainsKey("Page"));
        Assert.True(errors.ContainsKey("PageSize"));
    }

    // 3. GetTaskById
    [Fact]
    public async Task GetTaskById_EnforcesResourceLevelAuthorization_AndNotFound()
    {
        var (store, users, currentUser, time) = CreateFixture();
        store.Tasks.Add(new TaskItem { Code = "TSK-2", Title = "Other User Task", CreatedByUserId = "user-2", AssignedToUserId = "user-2" });
        var handler = new GetTaskByIdHandler(store, users, currentUser, new GetTaskByIdValidator(), time);

        var forbidden = await handler.HandleAsync(new GetTaskByIdQuery("TSK-2"));
        Assert.Equal(ResultErrorType.Forbidden, forbidden.ErrorType);

        var notFound = await handler.HandleAsync(new GetTaskByIdQuery("TSK-9999"));
        Assert.Equal(ResultErrorType.NotFound, notFound.ErrorType);

        currentUser.UserId = "admin-1";
        currentUser.IsAdmin = true;
        var allowed = await handler.HandleAsync(new GetTaskByIdQuery("TSK-2"));
        Assert.True(allowed.IsSuccess);
        Assert.Equal("TSK-2", allowed.Value!.Code);
    }

    // 4. UpdateTask
    [Fact]
    public async Task UpdateTask_RegeneratesConcurrencyStamp_AndRejectsStaleStamp()
    {
        var (store, users, currentUser, time) = CreateFixture();
        var initialStamp = Guid.NewGuid();
        var task = new TaskItem
        {
            Code = "TSK-10",
            Title = "Original",
            CreatedByUserId = "user-1",
            AssignedToUserId = "user-1",
            ConcurrencyStamp = initialStamp
        };
        store.Tasks.Add(task);
        var handler = new UpdateTaskHandler(store, users, currentUser, new UpdateTaskValidator(), time);

        var stale = await handler.HandleAsync(new UpdateTaskCommand(
            "TSK-10", "Stale Update", null, TaskPriority.High, TaskItemStatus.InProgress, null, null, Guid.NewGuid()));
        Assert.Equal(ResultErrorType.Conflict, stale.ErrorType);

        var ok = await handler.HandleAsync(new UpdateTaskCommand(
            "TSK-10", "Fresh Update", "Updated desc", TaskPriority.High, TaskItemStatus.InProgress, new DateOnly(2025, 1, 1), null, initialStamp));
        Assert.True(ok.IsSuccess);
        Assert.Equal("Fresh Update", task.Title);
        Assert.NotEqual(initialStamp, task.ConcurrencyStamp);
    }

    [Fact]
    public async Task UpdateTask_StandardUserCannotEditOthersTask()
    {
        var (store, users, currentUser, time) = CreateFixture();
        var stamp = Guid.NewGuid();
        store.Tasks.Add(new TaskItem
        {
            Code = "TSK-11",
            Title = "User2 Task",
            CreatedByUserId = "user-2",
            AssignedToUserId = "user-2",
            ConcurrencyStamp = stamp
        });
        var handler = new UpdateTaskHandler(store, users, currentUser, new UpdateTaskValidator(), time);

        var res = await handler.HandleAsync(new UpdateTaskCommand(
            "TSK-11", "Hijack", null, TaskPriority.Critical, TaskItemStatus.Done, null, null, stamp));

        Assert.Equal(ResultErrorType.Forbidden, res.ErrorType);
    }

    // 5. UpdateTaskStatus
    [Fact]
    public async Task UpdateTaskStatus_EnforcesRbacAndConcurrency()
    {
        var (store, _, currentUser, time) = CreateFixture();
        var stamp = Guid.NewGuid();
        var task = new TaskItem
        {
            Code = "TSK-20",
            Title = "Status Task",
            CreatedByUserId = "user-1",
            AssignedToUserId = "user-1",
            Status = TaskItemStatus.ToDo,
            ConcurrencyStamp = stamp
        };
        store.Tasks.Add(task);
        var handler = new UpdateTaskStatusHandler(store, currentUser, new UpdateTaskStatusValidator(), time);

        var conflict = await handler.HandleAsync(new UpdateTaskStatusCommand("TSK-20", TaskItemStatus.Done, Guid.NewGuid()));
        Assert.Equal(ResultErrorType.Conflict, conflict.ErrorType);

        var ok = await handler.HandleAsync(new UpdateTaskStatusCommand("TSK-20", TaskItemStatus.Done, stamp));
        Assert.True(ok.IsSuccess);
        Assert.Equal(TaskItemStatus.Done, task.Status);
        Assert.NotEqual(stamp, task.ConcurrencyStamp);

        currentUser.UserId = "user-2";
        var forbidden = await handler.HandleAsync(new UpdateTaskStatusCommand("TSK-20", TaskItemStatus.ToDo, task.ConcurrencyStamp));
        Assert.Equal(ResultErrorType.Forbidden, forbidden.ErrorType);
    }

    // 6. AssignTask
    [Fact]
    public async Task AssignTask_RequiresAdminAndActiveTargetAndValidStamp()
    {
        var (store, users, currentUser, time) = CreateFixture();
        var stamp = Guid.NewGuid();
        var task = new TaskItem
        {
            Code = "TSK-30",
            Title = "Assign Target",
            CreatedByUserId = "admin-1",
            AssignedToUserId = "user-1",
            ConcurrencyStamp = stamp
        };
        store.Tasks.Add(task);
        var handler = new AssignTaskHandler(store, users, currentUser, new AssignTaskValidator(), time);

        var nonAdmin = await handler.HandleAsync(new AssignTaskCommand("TSK-30", "user-2", stamp));
        Assert.Equal(ResultErrorType.Forbidden, nonAdmin.ErrorType);

        currentUser.UserId = "admin-1";
        currentUser.IsAdmin = true;

        var inactiveTarget = await handler.HandleAsync(new AssignTaskCommand("TSK-30", "inactive-1", stamp));
        Assert.Equal(ResultErrorType.Validation, inactiveTarget.ErrorType);

        var ok = await handler.HandleAsync(new AssignTaskCommand("TSK-30", "user-2", stamp));
        Assert.True(ok.IsSuccess);
        Assert.Equal("user-2", task.AssignedToUserId);
        Assert.NotEqual(stamp, task.ConcurrencyStamp);
    }

    // 7. DeleteTask
    [Fact]
    public async Task DeleteTask_EnforcesRbac_AndRemovesAuthorizedTask()
    {
        var (store, _, currentUser, _) = CreateFixture();
        store.Tasks.Add(new TaskItem
        {
            Code = "TSK-40",
            Title = "Delete Me",
            CreatedByUserId = "user-2",
            AssignedToUserId = "user-2"
        });
        var handler = new DeleteTaskHandler(store, currentUser, new DeleteTaskValidator());

        var forbidden = await handler.HandleAsync(new DeleteTaskCommand("TSK-40"));
        Assert.Equal(ResultErrorType.Forbidden, forbidden.ErrorType);
        Assert.Single(store.Tasks);

        currentUser.UserId = "user-2";
        var ok = await handler.HandleAsync(new DeleteTaskCommand("TSK-40"));
        Assert.True(ok.IsSuccess);
        Assert.Empty(store.Tasks);
    }

    [Fact]
    public void TaskValidators_RejectInvalidEnumValues()
    {
        var createValidator = new CreateTaskValidator(new FixedTimeProvider(FixedNow));
        var createErrors = createValidator.Validate(new CreateTaskCommand(
            "Valid Title", null, (TaskPriority)(-1), (TaskItemStatus)(-1), null, null));
        Assert.True(createErrors.ContainsKey("Priority"));
        Assert.True(createErrors.ContainsKey("Status"));

        var updateValidator = new UpdateTaskValidator();
        var updateErrors = updateValidator.Validate(new UpdateTaskCommand(
            "TSK-101", "Valid Title", null, (TaskPriority)99, (TaskItemStatus)99, null, null, Guid.NewGuid()));
        Assert.True(updateErrors.ContainsKey("Priority"));
        Assert.True(updateErrors.ContainsKey("Status"));

        var statusValidator = new UpdateTaskStatusValidator();
        var statusErrors = statusValidator.Validate(new UpdateTaskStatusCommand(
            "TSK-101", (TaskItemStatus)99, Guid.NewGuid()));
        Assert.True(statusErrors.ContainsKey("NewStatus"));
    }
}
