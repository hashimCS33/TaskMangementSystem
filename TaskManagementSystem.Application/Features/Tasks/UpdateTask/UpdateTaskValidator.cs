using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Features.Tasks.UpdateTask;

public sealed class UpdateTaskValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(UpdateTaskCommand command)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(command.Code))
        {
            errors[nameof(command.Code)] = ["Task code is required."];
        }

        var title = command.Title?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title))
        {
            errors[nameof(command.Title)] = ["Task title is required."];
        }
        else if (title.Length > 200)
        {
            errors[nameof(command.Title)] = ["Task title must be 200 characters or fewer."];
        }

        if (command.Description is not null && command.Description.Length > 2000)
        {
            errors[nameof(command.Description)] = ["Description must be 2000 characters or fewer."];
        }

        if (!Enum.IsDefined(command.Priority))
        {
            errors[nameof(command.Priority)] = ["Invalid priority value."];
        }

        if (!Enum.IsDefined(command.Status))
        {
            errors[nameof(command.Status)] = ["Invalid status value."];
        }

        if (command.ConcurrencyStamp == Guid.Empty)
        {
            errors[nameof(command.ConcurrencyStamp)] = ["Missing concurrency token. Reload the page and try again."];
        }

        return errors;
    }
}
