using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using CoachHub.API.Media;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Media;
using CoachHub.IntegrationTests.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace CoachHub.IntegrationTests.Media;

public sealed class UploadLimitTests(CoachHubApiFactory factory) : IClassFixture<CoachHubApiFactory>
{
    [Fact]
    public void Every_upload_route_declares_its_limit()
    {
        var missing = typeof(Program).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(action => action.GetParameters().Any(x => x.ParameterType == typeof(IFormFile)))
            .Where(action => action.GetCustomAttribute<UploadLimitAttribute>() is null)
            .Select(action => $"{action.DeclaringType!.Name}.{action.Name}");

        Assert.Empty(missing);
    }

    [Fact]
    public void A_file_of_exactly_the_limit_passes_with_its_form_and_the_server_enforces_the_rest()
    {
        var limit = MediaService.MaximumSharedFileSizeBytes;
        var size = new BodySize();

        Check(limit, limit + 500, size);
        Assert.Equal(limit + 1024 * 1024, size.MaxRequestBodySize);
        Assert.Throws<ValidationException>(() => Check(limit, limit + 1024 * 1024 + 1, size));
    }

    [Theory]
    [InlineData("en", "The file exceeds the 20 MB limit.")]
    [InlineData("ar", "حجم الملف يتجاوز الحد المسموح (20 ميغابايت).")]
    public async Task A_request_over_the_limit_answers_in_the_readers_language(string language, string message)
    {
        using var admin = factory.CreateAdminClient();
        admin.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue(language));
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(new byte[MediaService.MaximumFileSizeBytes + 2 * 1024 * 1024]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", "large.png");

        var response = await admin.PostAsync("/api/v1/media", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(message, problem.RootElement.GetProperty("errors").GetProperty("file")[0].GetString());
    }

    /// <summary>The framework buffers a large file on disk before the action runs, so that can fail for lack of space too.</summary>
    [Fact]
    public async Task A_disk_that_fills_up_while_the_upload_is_received_is_reported_as_full()
    {
        Assert.True((await Assert.ThrowsAsync<FileNotSavedException>(() => ReceiveAsync(new IOException("Full", 28)))).StorageFull);
        // Any other broken upload stays with the framework.
        await ReceiveAsync(new InvalidDataException("Broken form"));
    }

    private static async Task ReceiveAsync(Exception error)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "multipart/form-data; boundary=x";
        http.Features.Set<IFormFeature>(new BrokenForm(error));
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        await new UploadLimitAttribute(1).OnResourceExecutionAsync(
            new ResourceExecutingContext(action, [], []), () => Task.FromResult(new ResourceExecutedContext(action, [])));
    }

    private static void Check(long limit, long contentLength, BodySize size)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentLength = contentLength;
        http.Features.Set<IHttpMaxRequestBodySizeFeature>(size);
        new UploadLimitAttribute(limit).OnAuthorization(
            new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), []));
    }

    private sealed class BrokenForm(Exception error) : IFormFeature
    {
        public bool HasFormContentType => true;
        public IFormCollection? Form { get; set; }
        public IFormCollection ReadForm() => throw error;
        public Task<IFormCollection> ReadFormAsync(CancellationToken cancellationToken) => Task.FromException<IFormCollection>(error);
    }

    private sealed class BodySize : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;
        public long? MaxRequestBodySize { get; set; }
    }
}
