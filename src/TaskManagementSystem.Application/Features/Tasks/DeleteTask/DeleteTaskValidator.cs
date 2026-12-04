namespace TaskManagementSystem.Application.Features.Tasks.DeleteTask;

public sealed class DeleteTaskValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(DeleteTaskCommand command)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(command.Code))
        {
            errors[nameof(command.Code)] = ["Task code is required."];
        }
        return errors;
    }
}
