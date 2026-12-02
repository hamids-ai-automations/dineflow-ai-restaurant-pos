namespace DineFlow.Application.Common;

/// <summary>
/// Uniform result wrapper. Services return failures instead of throwing for expected
/// business-rule violations so the UI can render a friendly message.
/// </summary>
public class Result
{
    public bool Succeeded { get; init; }
    public string? Error { get; init; }
    public string? ErrorCode { get; init; }

    public static Result Ok() => new() { Succeeded = true };
    public static Result Fail(string error, string? code = null) => new() { Succeeded = false, Error = error, ErrorCode = code };
}

public sealed class Result<T> : Result
{
    public T? Value { get; init; }

    public static Result<T> Ok(T value) => new() { Succeeded = true, Value = value };
    public static new Result<T> Fail(string error, string? code = null) => new() { Succeeded = false, Error = error, ErrorCode = code };
}

/// <summary>Thrown when a business invariant is broken; mapped to a 400 by the API.</summary>
public class DomainRuleException : Exception
{
    public string Code { get; }

    public DomainRuleException(string code, string message) : base(message) => Code = code;
}
