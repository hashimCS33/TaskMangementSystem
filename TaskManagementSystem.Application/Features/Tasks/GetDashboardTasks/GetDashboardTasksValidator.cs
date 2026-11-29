namespace TaskManagementSystem.Application.Features.Tasks.GetDashboardTasks;

public sealed class GetDashboardTasksValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(GetDashboardTasksQuery query)
    {
        var errors = new Dictionary<string, string[]>();

        if (query.Page < 1)
        {
            errors[nameof(query.Page)] = ["Page number must be at least 1."];
        }

        if (query.PageSize is < 1 or > 25)
        {
            errors[nameof(query.PageSize)] = ["Page size must be between 1 and 25."];
        }

        if (query.Search is not null && query.Search.Length > 200)
        {
            errors[nameof(query.Search)] = ["Search query must be 200 characters or fewer."];
        }

        return errors;
    }
}
