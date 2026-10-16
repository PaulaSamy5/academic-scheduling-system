namespace CourseScheduling.Api.Common;

/// <summary>A request that breaks a business rule. The message is shown to the user, so it must be plain language.</summary>
public class BusinessRuleException(string message, int statusCode = StatusCodes.Status400BadRequest, object? details = null)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public object? Details { get; } = details;

    public static BusinessRuleException NotFound(string what) => new($"{what} was not found.", StatusCodes.Status404NotFound);

    public static BusinessRuleException Conflict(string message, object? details = null) =>
        new(message, StatusCodes.Status409Conflict, details);
}
