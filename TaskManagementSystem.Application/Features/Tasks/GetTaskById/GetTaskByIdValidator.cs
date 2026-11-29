namespace TaskManagementSystem.Application.Features.Tasks.GetTaskById;

public sealed class GetTaskByIdValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(GetTaskByIdQuery query)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(query.Code))
        {
            errors[nameof(query.Code)] = ["Task code is required."];
        }
        return errors;
    }
}
