namespace TaskManagementSystem.Application.Features.AdminUsers.GetUsers;

public sealed class GetUsersValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(GetUsersQuery query)
    {
        var errors = new Dictionary<string, string[]>();

        if (query.Search is not null && query.Search.Length > 200)
        {
            errors[nameof(query.Search)] = ["Search query must be 200 characters or fewer."];
        }

        return errors;
    }
}
