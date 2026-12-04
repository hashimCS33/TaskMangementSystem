using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Domain.Entities;
using TaskManagementSystem.Domain.Enums;
using TaskManagementSystem.Infrastructure.Identity;
using TaskManagementSystem.Infrastructure.Persistence;
using TaskManagementSystem.IntegrationTests.Infrastructure;
using Xunit;

namespace TaskManagementSystem.IntegrationTests;

public sealed class SecurityAndAuthIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SecurityAndAuthIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Register_WithOverpostedAdminRole_AssignsUserRoleOnly()
    {
        var client = _factory.CreateNoRedirectClient();
        var token = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, "/Account/Register");
        var email = $"overpost-{Guid.NewGuid():N}@taskflow.io";

        var response = await client.PostAsync("/Account/Register", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["FullName"] = "Overpost Tester",
            ["Email"] = email,
            ["Password"] = "StrongPass1!",
            ["ConfirmPassword"] = "StrongPass1!",
            ["Role"] = "Admin",
            ["IsAdmin"] = "true"
        }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var created = await userManager.FindByEmailAsync(email);
        Assert.NotNull(created);
        var roles = await userManager.GetRolesAsync(created);
        Assert.Single(roles);
        Assert.Equal(IdentityUserService.UserRole, roles[0]);

        var adminPage = await client.GetAsync("/Admin/Users");
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(adminPage));
    }

    [Fact]
    public async Task Login_WithExternalOpenRedirect_IgnoresExternalUrlAndRedirectsLocally()
    {
        var email = $"redirect-{Guid.NewGuid():N}@taskflow.io";
        await _factory.SeedUserAsync("Redirect User", email, "StrongPass1!", IdentityUserService.UserRole);

        var client = _factory.CreateNoRedirectClient();
        var response = await _factory.LoginAsync(client, email, "StrongPass1!", "https://evil.example/phish");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location?.ToString() ?? string.Empty;
        Assert.DoesNotContain("evil.example", location, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("/", location);
    }

    [Fact]
    public async Task Login_FiveConsecutiveFailures_LocksOutAccountEvenWithCorrectPassword()
    {
        var email = $"lockout-{Guid.NewGuid():N}@taskflow.io";
        await _factory.SeedUserAsync("Lockout User", email, "StrongPass1!", IdentityUserService.UserRole);

        var client = _factory.CreateNoRedirectClient();
        for (var i = 0; i < 5; i++)
        {
            var fail = await _factory.LoginAsync(client, email, "WrongPassword9!");
            Assert.Equal(HttpStatusCode.OK, fail.StatusCode);
        }

        // 6th attempt with CORRECT password must still be rejected as locked out
        var lockedResp = await _factory.LoginAsync(client, email, "StrongPass1!");
        Assert.Equal(HttpStatusCode.OK, lockedResp.StatusCode);
        var html = await lockedResp.Content.ReadAsStringAsync();
        Assert.Contains("temporarily locked", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StateChangingPostEndpoints_WithoutAntiforgeryToken_Return400BadRequest()
    {
        var email = $"csrf-{Guid.NewGuid():N}@taskflow.io";
        await _factory.SeedUserAsync("CSRF Admin", email, "StrongPass1!", IdentityUserService.AdminRole);

        var client = _factory.CreateNoRedirectClient();
        var login = await _factory.LoginAsync(client, email, "StrongPass1!");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var createNoToken = await client.PostAsync("/Tasks/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Title"] = "Should fail CSRF"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, createNoToken.StatusCode);

        var deleteNoToken = await client.PostAsync("/Tasks/Delete", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["id"] = "TSK-1"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, deleteNoToken.StatusCode);

        var logoutNoToken = await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.BadRequest, logoutNoToken.StatusCode);

        var roleNoToken = await client.PostAsync("/Admin/Users/UpdateRole", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["userId"] = "any",
            ["newRole"] = "Admin"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, roleNoToken.StatusCode);
    }

    [Fact]
    public async Task StandardUser_PrivilegeEscalationAndIdorAttempts_AreDenied()
    {
        var userA = await _factory.SeedUserAsync("User A", $"usera-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.UserRole);
        var userB = await _factory.SeedUserAsync("User B", $"userb-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.UserRole);

        string taskCode;
        Guid stamp;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            taskCode = $"TSK-{Random.Shared.Next(50000, 99999)}";
            var task = new TaskItem
            {
                Code = taskCode,
                Title = "User B Private Task",
                CreatedByUserId = userB.Id,
                AssignedToUserId = userB.Id,
                Priority = TaskPriority.High,
                Status = TaskItemStatus.ToDo,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            stamp = task.ConcurrencyStamp;
            db.Tasks.Add(task);
            await db.SaveChangesAsync();
        }

        var clientA = _factory.CreateNoRedirectClient();
        var login = await _factory.LoginAsync(clientA, userA.Email!, "StrongPass1!");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var csrfToken = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(clientA, "/Tasks/Create");

        // Privilege escalation attempts
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(await clientA.GetAsync("/Admin/Users")));
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(await clientA.PostAsync("/Admin/Users/UpdateRole",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = csrfToken,
                ["userId"] = userA.Id,
                ["newRole"] = "Admin"
            }))));
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(await clientA.PostAsync($"/Tasks/Reassign/{taskCode}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = csrfToken,
                ["assigneeId"] = userA.Id,
                ["concurrencyStamp"] = stamp.ToString()
            }))));

        // IDOR attempts on User B's task
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(await clientA.GetAsync($"/Tasks/Details/{taskCode}")));
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(await clientA.GetAsync($"/Tasks/Edit/{taskCode}")));
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(await clientA.PostAsync($"/Tasks/UpdateStatus/{taskCode}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = csrfToken,
                ["status"] = "Done",
                ["concurrencyStamp"] = stamp.ToString()
            }))));
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(await clientA.PostAsync("/Tasks/Delete",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = csrfToken,
                ["id"] = taskCode
            }))));

        // Verify User B's task was NOT modified or deleted
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persisted = await db.Tasks.AsNoTracking().SingleOrDefaultAsync(t => t.Code == taskCode);
            Assert.NotNull(persisted);
            Assert.Equal(TaskItemStatus.ToDo, persisted.Status);
        }
    }

    [Fact]
    public async Task ImmediateDeactivation_RejectsExistingAuthenticatedCookieOnNextRequest()
    {
        var victim = await _factory.SeedUserAsync("Active Victim", $"victim-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.UserRole);
        var client = _factory.CreateNoRedirectClient();
        var login = await _factory.LoginAsync(client, victim.Email!, "StrongPass1!");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        // Before deactivation: Dashboard loads 200
        var before = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        // Admin deactivates the user via IdentityUserService
        using (var scope = _factory.Services.CreateScope())
        {
            var identityService = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            var toggle = await identityService.ToggleUserStatusAsync(victim.Id);
            Assert.True(toggle.IsSuccess);
            Assert.False(toggle.Value);
        }

        // Very next request with existing cookie MUST be immediately rejected
        var after = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.Contains("/Account/Login", after.Headers.Location?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImmediateRoleChange_DemotionAndPromotionTakeEffectOnVeryNextRequest()
    {
        var admin1 = await _factory.SeedUserAsync("Primary Admin", $"admin1-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);
        var admin2 = await _factory.SeedUserAsync("Demoted Admin", $"admin2-{Guid.NewGuid():N}@taskflow.io", "StrongPass1!", IdentityUserService.AdminRole);

        var client2 = _factory.CreateNoRedirectClient();
        Assert.Equal(HttpStatusCode.Redirect, (await _factory.LoginAsync(client2, admin2.Email!, "StrongPass1!")).StatusCode);

        // Initially Admin -> can access /Admin/Users
        Assert.Equal(HttpStatusCode.OK, (await client2.GetAsync("/Admin/Users")).StatusCode);

        // Demote admin2 to User (admin1 remains active Admin)
        using (var scope = _factory.Services.CreateScope())
        {
            var identityService = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            var demote = await identityService.UpdateUserRoleAsync(admin2.Id, IdentityUserService.UserRole);
            Assert.True(demote.IsSuccess);
        }

        // Next request with existing cookie -> immediately denied Admin access!
        var afterDemote = await client2.GetAsync("/Admin/Users");
        Assert.True(CustomWebApplicationFactory.IsForbiddenOrRedirectTo403(afterDemote));

        // Promote admin2 back to Admin
        using (var scope = _factory.Services.CreateScope())
        {
            var identityService = scope.ServiceProvider.GetRequiredService<IIdentityUserService>();
            var promote = await identityService.UpdateUserRoleAsync(admin2.Id, IdentityUserService.AdminRole);
            Assert.True(promote.IsSuccess);
        }

        // Next request with existing cookie -> immediately regains Admin access!
        var afterPromote = await client2.GetAsync("/Admin/Users");
        Assert.Equal(HttpStatusCode.OK, afterPromote.StatusCode);
        Assert.NotNull(admin1);
    }

    [Fact]
    public async Task SecurityHeaders_ArePresent_AndKestrelServerHeaderIsAbsent()
    {
        var client = _factory.CreateNoRedirectClient();
        var response = await client.GetAsync("/Account/Login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("X-Content-Type-Options", out var nosniff));
        Assert.Contains("nosniff", nosniff);
        Assert.True(response.Headers.TryGetValues("X-Frame-Options", out var xfo));
        Assert.Contains("DENY", xfo);
        Assert.True(response.Headers.TryGetValues("Referrer-Policy", out var rp));
        Assert.Contains("strict-origin-when-cross-origin", rp);
        Assert.True(response.Headers.TryGetValues("Permissions-Policy", out _));
        Assert.True(response.Headers.TryGetValues("Content-Security-Policy", out var cspValues));
        var csp = string.Join(" ", cspValues);
        Assert.Contains("script-src 'self'", csp);
        Assert.DoesNotContain("unsafe-eval", csp);
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task RegisterValidationFailure_NeverEchoesSubmittedPasswordsInHtml()
    {
        var client = _factory.CreateNoRedirectClient();
        var token = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, "/Account/Register");
        const string secretPassword = "UniqueSecretPassword987!";
        const string secretConfirm = "DifferentSecretConfirm654!";

        var response = await client.PostAsync("/Account/Register", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["FullName"] = "Echo Guard User",
            ["Email"] = $"echo-{Guid.NewGuid():N}@taskflow.io",
            ["Password"] = secretPassword,
            ["ConfirmPassword"] = secretConfirm
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(secretPassword, html, StringComparison.Ordinal);
        Assert.DoesNotContain(secretConfirm, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuthEndpoints_RateLimiting_Returns429WhenPermitLimitExceeded()
    {
        await using var limitedFactory = new CustomWebApplicationFactory(authPermitLimit: 3);
        await limitedFactory.InitializeAsync();

        var client = limitedFactory.CreateNoRedirectClient();
        var token = await CustomWebApplicationFactory.GetAntiforgeryTokenAsync(client, "/Account/Login");

        for (var i = 0; i < 3; i++)
        {
            var resp = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["Email"] = "nobody@taskflow.io",
                ["Password"] = "WrongPass1!"
            }));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, resp.StatusCode);
        }

        var throttled = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Email"] = "nobody@taskflow.io",
            ["Password"] = "WrongPass1!"
        }));
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
    }

    [Fact]
    public async Task ErrorEndpoint_OutOfRangeStatusCode_ClampedTo500()
    {
        var client = _factory.CreateNoRedirectClient();
        var response = await client.GetAsync("/Error/999");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }
}
