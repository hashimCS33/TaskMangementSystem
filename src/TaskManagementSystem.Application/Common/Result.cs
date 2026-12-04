namespace TaskManagementSystem.Application.Common;

public enum ResultErrorType
{
    None = 0,
    Validation = 1,
    NotFound = 2,
    Forbidden = 3,
    Conflict = 4,
    Failure = 5
}

public sealed record Result
{
    public bool IsSuccess { get; init; }
    public ResultErrorType ErrorType { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyDictionary<string, string[]> ValidationErrors { get; init; } = new Dictionary<string, string[]>();

    public static Result Success() => new() { IsSuccess = true };

    public static Result ValidationFailure(IReadOnlyDictionary<string, string[]> errors, string message = "Validation failed.") =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Validation, ErrorMessage = message, ValidationErrors = errors };

    public static Result NotFound(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.NotFound, ErrorMessage = message };

    public static Result Forbidden(string message = "You do not have permission to perform this action.") =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Forbidden, ErrorMessage = message };

    public static Result Conflict(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Conflict, ErrorMessage = message };

    public static Result Failure(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Failure, ErrorMessage = message };
}

public sealed record Result<T>
{
    public bool IsSuccess { get; init; }
    public T? Value { get; init; }
    public ResultErrorType ErrorType { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyDictionary<string, string[]> ValidationErrors { get; init; } = new Dictionary<string, string[]>();

    public static Result<T> Success(T value) => new() { IsSuccess = true, Value = value };

    public static Result<T> ValidationFailure(IReadOnlyDictionary<string, string[]> errors, string message = "Validation failed.") =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Validation, ErrorMessage = message, ValidationErrors = errors };

    public static Result<T> NotFound(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.NotFound, ErrorMessage = message };

    public static Result<T> Forbidden(string message = "You do not have permission to perform this action.") =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Forbidden, ErrorMessage = message };

    public static Result<T> Conflict(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Conflict, ErrorMessage = message };

    public static Result<T> Failure(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Failure, ErrorMessage = message };
}
