using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseScheduling.Api.Common;

/// <summary>Turns business-rule and database-constraint failures into ProblemDetails with user-readable messages.</summary>
public sealed class ApiExceptionHandler(IProblemDetailsService problemDetails, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title, details) = exception switch
        {
            BusinessRuleException e => (e.StatusCode, e.Message, e.Details),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } =>
                (StatusCodes.Status409Conflict, "A record with the same details already exists.", null),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } } =>
                (StatusCodes.Status409Conflict, "This record is still in use and cannot be removed.", null),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.CheckViolation } pg } =>
                (StatusCodes.Status400BadRequest, $"The data breaks a scheduling rule ({pg.ConstraintName}).", null),
            _ => (0, string.Empty, null),
        };

        if (status == 0)
        {
            logger.LogError(exception, "Unhandled error");
            return false;
        }

        context.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title };
        if (details is not null)
        {
            problem.Extensions["details"] = details;
        }

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = problem,
            Exception = exception,
        });
    }
}
