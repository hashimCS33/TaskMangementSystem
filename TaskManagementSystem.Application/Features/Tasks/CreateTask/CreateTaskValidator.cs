using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Features.Tasks.CreateTask;

public sealed class CreateTaskValidator
{
    private readonly TimeProvider _timeProvider;

    public CreateTaskValidator(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public IReadOnlyDictionary<string, string[]> Validate(CreateTaskCommand command)
    {
        var errors = new Dictionary<string, string[]>();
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

        // FR-TASK-02: Reject past deadlines on creation (UTC DateOnly)
        var todayUtc = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        if (command.Deadline.HasValue && command.Deadline.Value < todayUtc)
        {
            errors[nameof(command.Deadline)] = ["Deadline cannot be in the past. Choose today or a future date."];
        }

        return errors;
    }
}
