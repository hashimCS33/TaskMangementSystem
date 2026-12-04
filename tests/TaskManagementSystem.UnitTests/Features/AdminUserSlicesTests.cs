using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Features.AdminUsers.GetUsers;
using TaskManagementSystem.Application.Features.AdminUsers.ToggleUserStatus;
using TaskManagementSystem.Application.Features.AdminUsers.UpdateUserRole;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.UnitTests.Fakes;
using Xunit;

namespace TaskManagementSystem.UnitTests.Features;

public sealed class AdminUserSlicesTests
{
    private static (FakeIdentityUserService Users, FakeCurrentUserService CurrentUser) CreateFixture()
    {
        var users = new FakeIdentityUserService();
        users.Users.AddRange([
            new AppUserSummary("admin-1", "Tariq Al-Mansoor", "admin@taskflow.io", "Admin", true),
            new AppUserSummary("user-1", "Nadia Hassan", "nadia@taskflow.io", "User", true),
            new AppUserSummary("user-2", "Omar Karim", "omar@taskflow.io", "User", false)
        ]);
        var currentUser = new FakeCurrentUserService { UserId = "admin-1", IsAdmin = true, IsAuthenticated = true };
        return (users, currentUser);
    }

    // 8. GetUsers
    [Fact]
    public async Task GetUsers_NonAdminForbidden_AdminFiltersCorrectly()
    {
        var (users, currentUser) = CreateFixture();
        var handler = new GetUsersHandler(users, currentUser, new GetUsersValidator());

        currentUser.IsAdmin = false;
        var forbidden = await handler.HandleAsync(new GetUsersQuery(null, null, null));
        Assert.Equal(ResultErrorType.Forbidden, forbidden.ErrorType);

        currentUser.IsAdmin = true;
        var filtered = await handler.HandleAsync(new GetUsersQuery("nadia", "User", "Active"));
        Assert.True(filtered.IsSuccess);
        Assert.Equal(3, filtered.Value!.TotalUsers);
        Assert.Equal(1, filtered.Value.ActiveAdminsCount);
        var match = Assert.Single(filtered.Value.Users);
        Assert.Equal("user-1", match.Id);
    }

    // 9. UpdateUserRole
    [Fact]
    public async Task UpdateUserRole_ValidatesRole_EnforcesAdmin_AndProtectsLastActiveAdmin()
    {
        var (users, currentUser) = CreateFixture();
        var handler = new UpdateUserRoleHandler(users, currentUser, new UpdateUserRoleValidator());

        var invalidRole = await handler.HandleAsync(new UpdateUserRoleCommand("user-1", "SuperAdmin"));
        Assert.Equal(ResultErrorType.Validation, invalidRole.ErrorType);

        var lastAdminBlocked = await handler.HandleAsync(new UpdateUserRoleCommand("admin-1", "User"));
        Assert.Equal(ResultErrorType.Conflict, lastAdminBlocked.ErrorType);

        var promoteOk = await handler.HandleAsync(new UpdateUserRoleCommand("user-1", "Admin"));
        Assert.True(promoteOk.IsSuccess);

        var demoteNowAllowed = await handler.HandleAsync(new UpdateUserRoleCommand("admin-1", "User"));
        Assert.True(demoteNowAllowed.IsSuccess);

        currentUser.IsAdmin = false;
        var forbidden = await handler.HandleAsync(new UpdateUserRoleCommand("user-1", "User"));
        Assert.Equal(ResultErrorType.Forbidden, forbidden.ErrorType);
    }

    // 10. ToggleUserStatus
    [Fact]
    public async Task ToggleUserStatus_ProtectsLastActiveAdmin_AndTogglesStandardUser()
    {
        var (users, currentUser) = CreateFixture();
        var handler = new ToggleUserStatusHandler(users, currentUser, new ToggleUserStatusValidator());

        var emptyId = await handler.HandleAsync(new ToggleUserStatusCommand(""));
        Assert.Equal(ResultErrorType.Validation, emptyId.ErrorType);

        var lastAdminBlocked = await handler.HandleAsync(new ToggleUserStatusCommand("admin-1"));
        Assert.Equal(ResultErrorType.Conflict, lastAdminBlocked.ErrorType);

        var deactivateUser = await handler.HandleAsync(new ToggleUserStatusCommand("user-1"));
        Assert.True(deactivateUser.IsSuccess);
        Assert.False(deactivateUser.Value);

        var reactivateUser = await handler.HandleAsync(new ToggleUserStatusCommand("user-1"));
        Assert.True(reactivateUser.IsSuccess);
        Assert.True(reactivateUser.Value);

        currentUser.IsAdmin = false;
        var forbidden = await handler.HandleAsync(new ToggleUserStatusCommand("user-1"));
        Assert.Equal(ResultErrorType.Forbidden, forbidden.ErrorType);
    }
}
