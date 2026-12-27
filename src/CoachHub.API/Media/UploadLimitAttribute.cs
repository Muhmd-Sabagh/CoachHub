using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Media;
using CoachHub.Infrastructure.Media;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CoachHub.API.Media;

/// <summary>
/// The largest file a route takes. The request may be 1 MB larger, for the form around the file, so a file of exactly
/// the limit is accepted. A larger request is refused before it is read, with the same message as a file that is too
/// large; the framework's own message is English only and names bytes.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UploadLimitAttribute(long fileBytes) : Attribute, IAuthorizationFilter, IAsyncResourceFilter
{
    private const long FormBytes = 1024 * 1024;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var limit = fileBytes + FormBytes;
        if (context.HttpContext.Request.ContentLength > limit)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["file"] = [$"The file exceeds the {fileBytes / (1024 * 1024)} MB limit."]
            });
        // Also stops a request that does not declare its length. The feature is absent on the test server.
        if (context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
            feature.MaxRequestBodySize = limit;
    }

    /// <summary>
    /// Reads the form before the action's parameters are bound. The framework buffers the file on disk, and would report
    /// a full disk as a wrong request, in English. Every other problem is left to it: it keeps the outcome of this read.
    /// </summary>
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (request.HasFormContentType)
        {
            try
            {
                await request.ReadFormAsync(context.HttpContext.RequestAborted);
            }
            catch (IOException exception) when (DiskErrors.IsFull(exception))
            {
                throw new FileNotSavedException(storageFull: true, exception);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException) { }
        }
        await next();
    }
}
