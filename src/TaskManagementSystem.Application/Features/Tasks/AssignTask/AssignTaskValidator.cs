namespace TaskManagementSystem.Application.Features.Tasks.AssignTask;

public sealed class AssignTaskValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(AssignTaskCommand command)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(command.Code))
        {
            errors[nameof(command.Code)] = ["Task code is required."];
        }

        if (string.IsNullOrWhiteSpace(command.AssigneeUserId))
        {
            errors[nameof(command.AssigneeUserId)] = ["Assignee is required."];
        }

        if (command.ConcurrencyStamp == Guid.Empty)
        {
            errors[nameof(command.ConcurrencyStamp)] = ["Missing concurrency token."];
        }

        return errors;
    }
}
