namespace TaskManagementSystem.Application.Features.AdminUsers.UpdateUserRole;

public sealed class UpdateUserRoleValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(UpdateUserRoleCommand command)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(command.TargetUserId))
        {
            errors[nameof(command.TargetUserId)] = ["Target user is required."];
        }

        if (command.NewRole is not ("Admin" or "User"))
        {
            errors[nameof(command.NewRole)] = ["Role must be either Admin or User."];
        }

        return errors;
    }
}
