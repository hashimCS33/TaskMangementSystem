using TaskManagementSystem.Application.Common;
using TaskManagementSystem.Application.Interfaces;

namespace TaskManagementSystem.Application.Features.AdminUsers.ToggleUserStatus;

public sealed class ToggleUserStatusHandler
{
    private readonly IIdentityUserService _userService;
    private readonly ICurrentUserService _currentUser;
    private readonly ToggleUserStatusValidator _validator;

    public ToggleUserStatusHandler(
        IIdentityUserService userService,
        ICurrentUserService currentUser,
        ToggleUserStatusValidator validator)
    {
        _userService = userService;
        _currentUser = currentUser;
        _validator = validator;
    }

    public async Task<Result<bool>> HandleAsync(
        ToggleUserStatusCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.IsAdmin)
        {
            return Result<bool>.Forbidden();
        }

        var errors = _validator.Validate(command);
        if (errors.Count > 0)
        {
            return Result<bool>.ValidationFailure(errors);
        }

        return await _userService.ToggleUserStatusAsync(command.TargetUserId.Trim(), cancellationToken);
    }
}
