using TaskManagementSystem.Domain.Enums;

namespace TaskManagementSystem.Application.Features.Tasks.UpdateTaskStatus;

public sealed class UpdateTaskStatusValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(UpdateTaskStatusCommand command)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(command.Code))
        {
            errors[nameof(command.Code)] = ["Task code is required."];
        }

        if (!Enum.IsDefined(command.NewStatus))
        {
            errors[nameof(command.NewStatus)] = ["Invalid task status."];
        }

        if (command.ConcurrencyStamp == Guid.Empty)
        {
            errors[nameof(command.ConcurrencyStamp)] = ["Missing concurrency token."];
        }

        return errors;
    }
}
