namespace TaskManagementSystem.Application.Features.AdminUsers.ToggleUserStatus;

public sealed class ToggleUserStatusValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(ToggleUserStatusCommand command)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(command.TargetUserId))
        {
            errors[nameof(command.TargetUserId)] = ["Target user is required."];
        }
        return errors;
    }
}
