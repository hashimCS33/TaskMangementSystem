using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Application.Features.AdminUsers.UpdateUserRole;

public sealed class UpdateUserRoleHandler
{
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly UpdateUserRoleValidator _validator;

    public UpdateUserRoleHandler(
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        UpdateUserRoleValidator validator)
    {
        _userService = userService;
        _currentUser = currentUser;
        _validator = validator;
    }

    public async Task<Result> HandleAsync(
        UpdateUserRoleCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.IsAdmin)
        {
            return Result.Forbidden();
        }

        var errors = _validator.Validate(command);
        if (errors.Count > 0)
        {
            return Result.ValidationFailure(errors);
        }

        return await _userService.UpdateUserRoleAsync(command.TargetUserId.Trim(), command.NewRole, cancellationToken);
    }
}
