namespace CoreAPI.Application.Common;

public enum ErrorType { Validation, Unauthorized, NotFound, Conflict, TooLarge, TooManyRequests, Unavailable }

/// <summary>A failure a service reports; the API layer turns it into a ProblemDetails response.</summary>
public sealed record Error(ErrorType Type, string Message, IReadOnlyDictionary<string, string[]>? Fields = null)
{
    public static Error Validation(string message) => new(ErrorType.Validation, message);
    public static Error Validation(IReadOnlyDictionary<string, string[]> fields) =>
        new(ErrorType.Validation, "One or more validation errors occurred.", fields);
    public static Error Unauthorized(string message) => new(ErrorType.Unauthorized, message);
    public static Error NotFound(string message = "Not found.") => new(ErrorType.NotFound, message);
    public static Error Conflict(string message) => new(ErrorType.Conflict, message);
    public static Error TooLarge(string message) => new(ErrorType.TooLarge, message);
    public static Error TooManyRequests(string message) => new(ErrorType.TooManyRequests, message);
    public static Error Unavailable(string message) => new(ErrorType.Unavailable, message);
}

/// <summary>Success or an <see cref="Error"/> - services return this instead of throwing for expected failures.</summary>
public class Result
{
    public Error? Error { get; }
    public bool IsSuccess => Error is null;
    protected Result(Error? error) => Error = error;

    public static Result Success() => new(null);
    public static Result Failure(Error error) => new(error);
    public static implicit operator Result(Error error) => Failure(error);
}

public sealed class Result<T> : Result
{
    public T? Value { get; }
    private Result(T? value, Error? error) : base(error) => Value = value;

    public static Result<T> Success(T value) => new(value, null);
    public static implicit operator Result<T>(T value) => Success(value);
    public static implicit operator Result<T>(Error error) => new(default, error);
}
