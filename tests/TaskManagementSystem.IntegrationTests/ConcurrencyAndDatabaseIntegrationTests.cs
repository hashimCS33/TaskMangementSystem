using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Domain.Enums;
using TaskManagementSystem.Infrastructure.Identity;
using TaskManagementSystem.Infrastructure.Persistence;
using TaskManagementSystem.IntegrationTests.Infrastructure;
using Xunit;

namespace TaskManagementSystem.IntegrationTests;

public sealed class ConcurrencyAndDatabaseIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public ConcurrencyAndDatabaseIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task StaleConcurrencyStamp_BlocksOverwriteOnEditAndStatusUpdate_AndFreshUpdateRegeneratesStamp()
    {
        var admin = await _factory.SeedUserAsync("Concurrency Admin", $"conc-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);
        var taskCode = $"TSK-{Random.Shared.Next(10000, 49999)}";
        Guid initialStamp;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var task = new TaskItem
            {
                Code = taskCode,
                Title = "Initial Title",
                CreatedByUserId = admin.Id,
                AssignedToUserId = admin.Id,
                Priority = TaskPriority.Medium,
                Status = TaskItemStatus.ToDo,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            initialStamp = task.ConcurrencyStamp;
            db.Tasks.Add(task);
            await db.SaveChangesAsync();
        }

        var client = _factory.CreateNoRedirectClient();
        Assert.Equal(HttpStatusCode.Redirect, (await _factory.LoginAsync(client, admin.Email!, "StrongPass1!")).StatusCode);

        // Fresh edit succeeds and regenerates ConcurrencyStamp
        var token1 = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, $"/Tasks/Edit/{taskCode}");
        var freshEdit = await client.PostAsync($"/Tasks/Edit/{taskCode}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token1,
            ["Title"] = "Updated Title",
            ["Description"] = "Fresh edit",
            ["Priority"] = "High",
            ["Status"] = "In Progress",
            ["AssigneeId"] = admin.Id,
            ["ConcurrencyStamp"] = initialStamp.ToString()
        }));
        Assert.Equal(HttpStatusCode.Redirect, freshEdit.StatusCode);

        Guid regeneratedStamp;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var updated = await db.Tasks.AsNoTracking().SingleAsync(t => t.Code == taskCode);
            Assert.Equal("Updated Title", updated.Title);
            Assert.NotEqual(initialStamp, updated.ConcurrencyStamp);
            regeneratedStamp = updated.ConcurrencyStamp;
        }

        // Stale edit using initialStamp MUST fail with conflict and NOT overwrite "Updated Title"
        var token2 = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, $"/Tasks/Edit/{taskCode}");
        var staleEdit = await client.PostAsync($"/Tasks/Edit/{taskCode}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token2,
            ["Title"] = "Stale Overwrite Attempt",
            ["Priority"] = "Low",
            ["Status"] = "To Do",
            ["AssigneeId"] = admin.Id,
            ["ConcurrencyStamp"] = initialStamp.ToString()
        }));
        Assert.Equal(HttpStatusCode.OK, staleEdit.StatusCode);
        var staleHtml = await staleEdit.Content.ReadAsStringAsync();
        Assert.Contains("modified by another user", staleHtml, StringComparison.OrdinalIgnoreCase);

        // Stale status update using initialStamp MUST redirect with conflict=true
        var token3 = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, $"/Tasks/Details/{taskCode}");
        var staleStatus = await client.PostAsync($"/Tasks/UpdateStatus/{taskCode}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token3,
            ["status"] = "Done",
            ["concurrencyStamp"] = initialStamp.ToString()
        }));
        Assert.Equal(HttpStatusCode.Redirect, staleStatus.StatusCode);
        Assert.Contains("conflict=true", staleStatus.Headers.Location?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persisted = await db.Tasks.AsNoTracking().SingleAsync(t => t.Code == taskCode);
            Assert.Equal("Updated Title", persisted.Title);
            Assert.Equal(TaskItemStatus.InProgress, persisted.Status);
            Assert.Equal(regeneratedStamp, persisted.ConcurrencyStamp);
        }
    }

    [Fact]
    public async Task ConcurrentLastActiveAdminOperations_OnRealSqlServer_NeverLeaveZeroActiveAdmins()
    {
        // Use a dedicated isolated SQL Server database so exactly 2 active Admins exist
        await using var isolatedFactory = new CustomWebApplicationFactory();
        await isolatedFactory.InitializeAsync();

        var adminA = await isolatedFactory.SeedUserAsync("Admin A", "adminA@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);
        var adminB = await isolatedFactory.SeedUserAsync("Admin B", "adminB@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);

        // 1. Concurrent demotions of both active Admins via Task.WhenAll
        var demoteA = Task.Run(async () =>
        {
            using var scope = isolatedFactory.Services.CreateScope();
            var svc = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            return await svc.UpdateUserRoleAsync(adminA.Id, IdentityUserService.UserRole);
        });
        var demoteB = Task.Run(async () =>
        {
            using var scope = isolatedFactory.Services.CreateScope();
            var svc = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            return await svc.UpdateUserRoleAsync(adminB.Id, IdentityUserService.UserRole);
        });

        var demoteResults = await Task.WhenAll(demoteA, demoteB);
        Assert.Equal(1, demoteResults.Count(r => r.IsSuccess));
        Assert.Equal(1, demoteResults.Count(r => !r.IsSuccess && r.ErrorType == ResultErrorType.Conflict));

        // Promote both back to Admin, then test concurrent deactivations
        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            await svc.UpdateUserRoleAsync(adminA.Id, IdentityUserService.AdminRole);
            await svc.UpdateUserRoleAsync(adminB.Id, IdentityUserService.AdminRole);
        }

        var deactivateA = Task.Run(async () =>
        {
            using var scope = isolatedFactory.Services.CreateScope();
            var svc = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            return await svc.ToggleUserStatusAsync(adminA.Id);
        });
        var deactivateB = Task.Run(async () =>
        {
            using var scope = isolatedFactory.Services.CreateScope();
            var svc = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            return await svc.ToggleUserStatusAsync(adminB.Id);
        });

        var deactivateResults = await Task.WhenAll(deactivateA, deactivateB);
        Assert.Equal(1, deactivateResults.Count(r => r.IsSuccess));
        Assert.Equal(1, deactivateResults.Count(r => !r.IsSuccess && r.ErrorType == ResultErrorType.Conflict));

        // Final invariant check in SQL Server: exactly 1 active Admin remains
        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            var allUsers = await svc.GetAllUsersAsync();
            var activeAdminCount = allUsers.Count(u => u.Role == IdentityUserService.AdminRole && u.IsActive);
            Assert.Equal(1, activeAdminCount);
        }
    }

    [Fact]
    public async Task DatabaseIntegrity_UniqueCodeAndRestrictDeleteConstraints_AreEnforcedBySqlServer()
    {
        var user = await _factory.SeedUserAsync("Integrity User", $"int-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.UserRole);
        var duplicateCode = $"TSK-UNIQ-{Random.Shared.Next(1000, 9999)}";

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Tasks.Add(new TaskItem
            {
                Code = duplicateCode,
                Title = "First",
                CreatedByUserId = user.Id,
                AssignedToUserId = user.Id,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        // Duplicate Code must fail with DbUpdateException (SQL unique index)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Tasks.Add(new TaskItem
            {
                Code = duplicateCode,
                Title = "Duplicate",
                CreatedByUserId = user.Id,
                AssignedToUserId = user.Id,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Deleting a referenced user must fail with DbUpdateException (DeleteBehavior.Restrict)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var trackedUser = await db.Users.SingleAsync(u => u.Id == user.Id);
            db.Users.Remove(trackedUser);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task DashboardQueryEfficiency_DoesNotTriggerNPlusOneQueries()
    {
        await using var isolatedFactory = new CustomWebApplicationFactory();
        await isolatedFactory.InitializeAsync();

        var admin = await isolatedFactory.SeedUserAsync("Perf Admin", "perfadmin@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);
        var users = new List<ApplicationUser> { admin };
        for (var i = 1; i <= 4; i++)
        {
            users.Add(await isolatedFactory.SeedUserAsync($"Member {i}", $"member{i}@taskflow.io", "StrongPass1!", IdentityUserService.UserRole));
        }

        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            for (var i = 1; i <= 25; i++)
            {
                var assignee = users[i % users.Count];
                db.Tasks.Add(new TaskItem
                {
                    Code = $"TSK-{2000 + i}",
                    Title = $"Performance Task {i}",
                    CreatedByUserId = admin.Id,
                    AssignedToUserId = assignee.Id,
                    Priority = (TaskPriority)(i % 4),
                    Status = (TaskItemStatus)(i % 3),
                    Deadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(i - 10)),
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow
                });
            }
            await db.SaveChangesAsync();
        }

        var client = isolatedFactory.CreateNoRedirectClient();
        Assert.Equal(HttpStatusCode.Redirect, (await isolatedFactory.LoginAsync(client, admin.Email!, "StrongPass1!")).StatusCode);

        // Reset query counter right before GET / Dashboard
        isolatedFactory.QueryCounter.Reset();
        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Strict NFR-PERF-02 verification: Task/Dashboard EF Core queries MUST be <= 3
        Assert.InRange(isolatedFactory.QueryCounter.TaskQueryCount, 1, 3);
        // Identity/Auth queries measured separately: reduced via OPT-002/OPT-003 (no N+1 per-row user lookups across 25 tasks)
        Assert.InRange(isolatedFactory.QueryCounter.IdentityQueryCount, 1, 5);
    }

    [Fact]
    public async Task ConcurrentTaskCreation_OnRealSqlServer_GeneratesUniqueNonReusableSequenceCodes()
    {
        await using var isolatedFactory = new CustomWebApplicationFactory();
        await isolatedFactory.InitializeAsync();

        var admin = await isolatedFactory.SeedUserAsync("Seq Admin", "seqadmin@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);

        // 1. Fire 10 simultaneous task creations using the SQL Server TaskCodeSeq SEQUENCE
        var createTasks = Enumerable.Range(1, 10).Select(i => Task.Run(async () =>
        {
            using var scope = isolatedFactory.Services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<ITaskStore>();
            var code = await store.GenerateNextCodeAsync();
            var task = new TaskItem
            {
                Code = code,
                Title = $"Concurrent Task {i}",
                CreatedByUserId = admin.Id,
                AssignedToUserId = admin.Id,
                Priority = TaskPriority.Medium,
                Status = TaskItemStatus.ToDo,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            store.Add(task);
            var save = await store.SaveChangesWithConcurrencyAsync(null, null);
            Assert.True(save.IsSuccess);
            return code;
        }));

        var createdCodes = await Task.WhenAll(createTasks);
        Assert.Equal(10, createdCodes.Distinct(StringComparer.Ordinal).Count());

        // 2. Delete the newest task and confirm the next generated code NEVER reuses the deleted code
        var maxNumber = createdCodes
            .Select(c => int.Parse(c.Replace("TSK-", string.Empty, StringComparison.Ordinal)))
            .Max();
        var newestCode = $"TSK-{maxNumber}";

        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<ITaskStore>();
            var newest = await store.GetByCodeForUpdateAsync(newestCode);
            Assert.NotNull(newest);
            store.Remove(newest);
            var del = await store.SaveChangesWithConcurrencyAsync(null, null);
            Assert.True(del.IsSuccess);
        }

        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<ITaskStore>();
            var nextCode = await store.GenerateNextCodeAsync();
            Assert.NotEqual(newestCode, nextCode);
            var nextNumber = int.Parse(nextCode.Replace("TSK-", string.Empty, StringComparison.Ordinal));
            Assert.True(nextNumber > maxNumber);
        }
    }

    [Fact]
    public async Task InvalidEnumValues_RejectedWith400ValidationError_OnCreateEditAndUpdateStatus()
    {
        var admin = await _factory.SeedUserAsync("Enum Admin", $"enum-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);
        var client = _factory.CreateNoRedirectClient();
        Assert.Equal(HttpStatusCode.Redirect, (await _factory.LoginAsync(client, admin.Email!, "StrongPass1!")).StatusCode);

        // 1. Invalid Priority & Status on POST /Tasks/Create -> 400 Bad Request + validation errors
        var createToken = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, "/Tasks/Create");
        var badCreate = await client.PostAsync("/Tasks/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = createToken,
            ["Title"] = "Invalid Enum Task",
            ["Priority"] = "UltraMegaUrgent",
            ["Status"] = "Archived",
            ["AssigneeId"] = admin.Id
        }));
        Assert.Equal(HttpStatusCode.BadRequest, badCreate.StatusCode);
        var createHtml = await badCreate.Content.ReadAsStringAsync();
        Assert.Contains("Invalid priority value", createHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Invalid status value", createHtml, StringComparison.OrdinalIgnoreCase);

        // Seed a valid task for Edit & UpdateStatus checks
        string taskCode;
        Guid stamp;
        using (var scope = _factory.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<ITaskStore>();
            taskCode = await store.GenerateNextCodeAsync();
            var task = new TaskItem
            {
                Code = taskCode,
                Title = "Enum Guard Task",
                CreatedByUserId = admin.Id,
                AssignedToUserId = admin.Id,
                Priority = TaskPriority.High,
                Status = TaskItemStatus.ToDo,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            stamp = task.ConcurrencyStamp;
            store.Add(task);
            await store.SaveChangesWithConcurrencyAsync(null, null);
        }

        // 2. Invalid Status on POST /Tasks/Edit/{code} -> 400 Bad Request, DB unchanged
        var editToken = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, $"/Tasks/Edit/{taskCode}");
        var badEdit = await client.PostAsync($"/Tasks/Edit/{taskCode}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = editToken,
            ["Title"] = "Should Not Save",
            ["Priority"] = "BogusPriority",
            ["Status"] = "BogusStatus",
            ["AssigneeId"] = admin.Id,
            ["ConcurrencyStamp"] = stamp.ToString()
        }));
        Assert.Equal(HttpStatusCode.BadRequest, badEdit.StatusCode);

        // 3. Invalid Status on POST /Tasks/UpdateStatus/{code} -> 400 Bad Request, DB unchanged
        var statusToken = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, $"/Tasks/Details/{taskCode}");
        var badStatus = await client.PostAsync($"/Tasks/UpdateStatus/{taskCode}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = statusToken,
            ["status"] = "NotARealStatus",
            ["concurrencyStamp"] = stamp.ToString()
        }));
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persisted = await db.Tasks.AsNoTracking().SingleAsync(t => t.Code == taskCode);
            Assert.Equal("Enum Guard Task", persisted.Title);
            Assert.Equal(TaskPriority.High, persisted.Priority);
            Assert.Equal(TaskItemStatus.ToDo, persisted.Status);
        }
    }

    [Fact]
    public async Task SyncTaskCodeSequenceMigration_PopulatedDatabase_AdvancesSequenceAboveExistingCodes()
    {
        var dbName = $"TaskManagementSystemSeqSync_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connStr).Options;

        await using var db = new AppDbContext(options);
        try
        {
            // 1. Migrate only up to InitialCreate (simulating an existing populated pre-sequence DB)
            var migrator = db.Database.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            await migrator.MigrateAsync("20261129041252_InitialCreate");

            var userId = Guid.NewGuid().ToString();
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO [AspNetUsers] ([Id],[FullName],[IsActive],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnabled],[AccessFailedCount]) VALUES ({0},'Seed User',1,'seed@taskflow.io','SEED@TASKFLOW.IO','seed@taskflow.io','SEED@TASKFLOW.IO',1,0,0,1,0);",
                userId);

            db.Tasks.Add(new TaskItem
            {
                Code = "TSK-250",
                Title = "Pre-existing task before sequence migration",
                CreatedByUserId = userId,
                AssignedToUserId = userId,
                Priority = TaskPriority.Medium,
                Status = TaskItemStatus.ToDo,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            // 2. Apply remaining migrations (AddTaskCodeSequence + SyncTaskCodeSequence)
            await db.Database.MigrateAsync();

            // 3. Next generated code MUST be TSK-251 (never collides with TSK-250)
            var store = new TaskStore(db);
            var nextCode = await store.GenerateNextCodeAsync();
            Assert.Equal("TSK-251", nextCode);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task SqlGroupedKpiAndScopedCount_ReturnExactCountsAcrossStatusesOverdueAndAssignees()
    {
        await using var isolatedFactory = new CustomWebApplicationFactory();
        await isolatedFactory.InitializeAsync();

        var admin = await isolatedFactory.SeedUserAsync("KPI Admin", "kpiadmin@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);
        var user1 = await isolatedFactory.SeedUserAsync("KPI User 1", "kpiuser1@taskflow.io", "StrongPass1!", IdentityUserService.UserRole);
        var user2 = await isolatedFactory.SeedUserAsync("KPI User 2", "kpiuser2@taskflow.io", "StrongPass1!", IdentityUserService.UserRole);
        var today = new DateOnly(2026, 12, 4);

        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Tasks.AddRange([
                // Overdue ToDo (user1)
                new TaskItem { Code = "TSK-801", Title = "T1", CreatedByUserId = admin.Id, AssignedToUserId = user1.Id, Status = TaskItemStatus.ToDo, Deadline = today.AddDays(-2), CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow },
                // Two InProgress assigned to user1 (1 overdue, 1 future) -> should count 1 distinct active assignee for user1
                new TaskItem { Code = "TSK-802", Title = "T2", CreatedByUserId = admin.Id, AssignedToUserId = user1.Id, Status = TaskItemStatus.InProgress, Deadline = today.AddDays(-1), CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow },
                new TaskItem { Code = "TSK-803", Title = "T3", CreatedByUserId = user1.Id, AssignedToUserId = user1.Id, Status = TaskItemStatus.InProgress, Deadline = today.AddDays(3), CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow },
                // InProgress assigned to user2 -> 2nd distinct active assignee
                new TaskItem { Code = "TSK-804", Title = "T4", CreatedByUserId = admin.Id, AssignedToUserId = user2.Id, Status = TaskItemStatus.InProgress, Deadline = null, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow },
                // Done with past deadline -> MUST NOT count as Overdue
                new TaskItem { Code = "TSK-805", Title = "T5", CreatedByUserId = admin.Id, AssignedToUserId = user2.Id, Status = TaskItemStatus.Done, Deadline = today.AddDays(-5), CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow }
            ]);
            await db.SaveChangesAsync();
        }

        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<ITaskStore>();

            var adminKpi = await store.GetKpiSummaryAsync(admin.Id, isAdmin: true, today);
            Assert.Equal(5, adminKpi.Total);
            Assert.Equal(1, adminKpi.ToDo);
            Assert.Equal(3, adminKpi.InProgress);
            Assert.Equal(1, adminKpi.Done);
            Assert.Equal(2, adminKpi.Overdue);
            Assert.Equal(2, adminKpi.ActiveAssigneesInProgress);
            Assert.Equal(5, await store.GetScopedCountAsync(admin.Id, isAdmin: true));

            var user1Kpi = await store.GetKpiSummaryAsync(user1.Id, isAdmin: false, today);
            Assert.Equal(3, user1Kpi.Total);
            Assert.Equal(1, user1Kpi.ToDo);
            Assert.Equal(2, user1Kpi.InProgress);
            Assert.Equal(0, user1Kpi.Done);
            Assert.Equal(2, user1Kpi.Overdue);
            Assert.Equal(1, user1Kpi.ActiveAssigneesInProgress);
            Assert.Equal(3, await store.GetScopedCountAsync(user1.Id, isAdmin: false));
        }
    }

    [Fact]
    public async Task DetailsAndAdminUsers_QueryCountsAreReducedAfterOptimization()
    {
        await using var isolatedFactory = new CustomWebApplicationFactory();
        await isolatedFactory.InitializeAsync();

        var admin = await isolatedFactory.SeedUserAsync("Query Admin", "qadmin@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);
        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Tasks.Add(new TaskItem
            {
                Code = "TSK-901",
                Title = "Query Count Check",
                CreatedByUserId = admin.Id,
                AssignedToUserId = admin.Id,
                Priority = TaskPriority.Medium,
                Status = TaskItemStatus.ToDo,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var client = isolatedFactory.CreateNoRedirectClient();
        Assert.Equal(HttpStatusCode.Redirect, (await isolatedFactory.LoginAsync(client, admin.Email!, "StrongPass1!")).StatusCode);

        // 1. GET /Tasks/Details/TSK-901 -> <= 2 [Tasks] queries (byCode + scopedCount), <= 5 Identity queries (reduced from 9 total)
        isolatedFactory.QueryCounter.Reset();
        var detailsResp = await client.GetAsync("/Tasks/Details/TSK-901");
        Assert.Equal(HttpStatusCode.OK, detailsResp.StatusCode);
        Assert.InRange(isolatedFactory.QueryCounter.TaskQueryCount, 1, 2);
        Assert.InRange(isolatedFactory.QueryCounter.IdentityQueryCount, 1, 5);

        // 2. GET /Admin/Users -> 1 [Tasks] query (scopedCount only), <= 3 Identity queries (reduced from 6 total)
        isolatedFactory.QueryCounter.Reset();
        var adminResp = await client.GetAsync("/Admin/Users");
        Assert.Equal(HttpStatusCode.OK, adminResp.StatusCode);
        Assert.Equal(1, isolatedFactory.QueryCounter.TaskQueryCount);
        Assert.InRange(isolatedFactory.QueryCounter.IdentityQueryCount, 1, 3);
    }

    [Fact]
    public async Task ConcurrentUpdateStatusRace_SameInitiallyValidStamp_ProducesExactlyOneWriteAndOneConflict()
    {
        var admin = await _factory.SeedUserAsync("Race Admin", $"race-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);
        var taskCode = $"TSK-RACE-{Random.Shared.Next(1000, 9999)}";
        Guid initialStamp;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var task = new TaskItem
            {
                Code = taskCode,
                Title = "Same-Stamp Concurrency Race Target",
                CreatedByUserId = admin.Id,
                AssignedToUserId = admin.Id,
                Priority = TaskPriority.High,
                Status = TaskItemStatus.ToDo,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            initialStamp = task.ConcurrencyStamp;
            db.Tasks.Add(task);
            await db.SaveChangesAsync();
        }

        // Two independent authenticated clients racing with the EXACT SAME initially valid ConcurrencyStamp
        var clientA = _factory.CreateNoRedirectClient();
        var clientB = _factory.CreateNoRedirectClient();
        Assert.Equal(HttpStatusCode.Redirect, (await _factory.LoginAsync(clientA, admin.Email!, "StrongPass1!")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await _factory.LoginAsync(clientB, admin.Email!, "StrongPass1!")).StatusCode);

        var tokenA = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(clientA, $"/Tasks/Details/{taskCode}");
        var tokenB = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(clientB, $"/Tasks/Details/{taskCode}");

        var reqA = clientA.PostAsync($"/Tasks/UpdateStatus/{taskCode}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenA,
            ["status"] = "In Progress",
            ["concurrencyStamp"] = initialStamp.ToString()
        }));

        var reqB = clientB.PostAsync($"/Tasks/UpdateStatus/{taskCode}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenB,
            ["status"] = "Done",
            ["concurrencyStamp"] = initialStamp.ToString()
        }));

        var responses = await Task.WhenAll(reqA, reqB);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Redirect, r.StatusCode));

        var locA = responses[0].Headers.Location?.ToString() ?? string.Empty;
        var locB = responses[1].Headers.Location?.ToString() ?? string.Empty;
        var aWon = locA.Contains("updated=status", StringComparison.OrdinalIgnoreCase);
        var bWon = locB.Contains("updated=status", StringComparison.OrdinalIgnoreCase);
        var aConflict = locA.Contains("conflict=true", StringComparison.OrdinalIgnoreCase);
        var bConflict = locB.Contains("conflict=true", StringComparison.OrdinalIgnoreCase);

        // Exactly one winner and one conflict
        Assert.True((aWon && bConflict) || (bWon && aConflict),
            $"Expected exactly one write and one conflict, got locA='{locA}', locB='{locB}'.");

        // Direct SQL Server verification: ConcurrencyStamp regenerated & Status matches the winning request
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persisted = await db.Tasks.AsNoTracking().SingleAsync(t => t.Code == taskCode);
            Assert.NotEqual(initialStamp, persisted.ConcurrencyStamp);
            var expectedStatus = aWon ? TaskItemStatus.InProgress : TaskItemStatus.Done;
            Assert.Equal(expectedStatus, persisted.Status);
        }
    }
}
