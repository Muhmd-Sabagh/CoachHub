using System.Data.Common;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Media;
using CoachHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.Common.Errors;

public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // The reader left before the answer was ready (closed the tab, went to another page), which cancels the queries
        // that were running. SqlClient reports that as an SQL error. Nobody reads the answer, and nothing went wrong.
        if (httpContext.RequestAborted.IsCancellationRequested && StoppedByCancellation(exception))
        {
            logger.LogDebug("The caller left while processing {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        // The answer must not carry the database's own message; the log keeps it.
        var conflict = DatabaseConflicts.IsConflict(exception);
        if (conflict)
            logger.LogWarning(exception, "Simultaneous change while processing {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        var (statusCode, title) = exception switch
        {
            ValidationException => (StatusCodes.Status400BadRequest, "Validation failed"),
            ForbiddenException => (StatusCodes.Status403Forbidden, "Access denied"),
            NotFoundException or StoredFileMissingException => (StatusCodes.Status404NotFound, "Resource not found"),
            FileNotSavedException { StorageFull: true } => (StatusCodes.Status507InsufficientStorage, "Storage is full"),
            ConflictException => (StatusCodes.Status409Conflict, "Request conflict"),
            _ when conflict => (StatusCodes.Status409Conflict, "Request conflict"),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred")
        };

        if (statusCode == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(
                exception,
                "Unhandled exception while processing {Method} {Path}",
                httpContext.Request.Method,
                httpContext.Request.Path);
        }

        if (statusCode == StatusCodes.Status507InsufficientStorage)
            logger.LogError(exception, "There is no space left for uploaded files while processing {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        if (exception is StoredFileMissingException)
            logger.LogError(exception, "A stored file is missing while processing {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);

        httpContext.Response.StatusCode = statusCode;

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = conflict ? "The entry was changed at the same time. Reload and try again."
                : exception is StoredFileMissingException ? "The file is no longer available."
                : exception is FileNotSavedException notSaved
                    ? notSaved.StorageFull
                        ? "The file could not be saved because there is no storage space left. Contact your coach or administrator."
                        : "The file could not be saved. Try again."
                : statusCode == StatusCodes.Status500InternalServerError ? null : exception.Message,
            Instance = httpContext.Request.Path
        };

        if (exception is ValidationException validationException)
        {
            problemDetails.Extensions["errors"] = validationException.Errors;
        }

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problemDetails,
            Exception = exception
        });
    }

    private static bool StoppedByCancellation(Exception exception) =>
        exception is OperationCanceledException || exception.GetBaseException() is OperationCanceledException or DbException
            // SqlClient throws this instead when the cancellation arrives before the query is sent. Only the text tells
            // it from a bug of the same type.
            or InvalidOperationException { Message: "Operation cancelled by user." };
}
