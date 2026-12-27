using System.Net;
using CoachHub.API.Common.Hosting;
using CoachHub.IntegrationTests.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CoachHub.IntegrationTests.Security;

/// <summary>
/// The API serving the built web app. The content root is laid out like the deploy package: settings, an assembly and
/// uploads next to the web app's folder.
/// </summary>
public sealed class WebAppHostingTests : IClassFixture<CoachHubApiFactory>, IDisposable
{
    private const string Page = "<!doctype html><title>CoachHub app</title>";
    private const string Secret = "must-never-be-served";
    private readonly string _root = Directory.CreateTempSubdirectory("coachhub-site-").FullName;
    private readonly WebApplicationFactory<Program> _site;

    public WebAppHostingTests(CoachHubApiFactory factory)
    {
        foreach (var settings in new[] { "appsettings.json", "appsettings.Development.json" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, settings), Path.Combine(_root, settings));
        Write("web.config", Secret);
        Write("CoachHub.API.dll", Secret);
        Write("App_Data/upload.png", Secret);
        Write("webapp/index.html", Page);
        Write("webapp/favicon.ico", "icon");
        Write("webapp/main-OXLGRV36.js", new string('x', 5000));
        Write("webapp/chunk-B-s4XEwG.js", "export {}");
        Write("webapp/.env", Secret);
        _site = factory.WithWebHostBuilder(builder => builder.UseContentRoot(_root));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/login")]
    [InlineData("/clients/5f0c3f0e-1111-2222-3333-444444444444")]
    [InlineData("/reset-password?token=a.b")]
    public async Task App_pages_get_the_index_page_with_the_app_policy_and_are_checked_every_time(string path)
    {
        using var client = Client();
        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Page, await response.Content.ReadAsStringAsync());
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(WebAppHosting.ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
    }

    [Theory]
    [InlineData("/main-OXLGRV36.js")]
    [InlineData("/chunk-B-s4XEwG.js")]
    public async Task Hashed_files_are_cached_for_good(string path)
    {
        using var client = Client();
        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("immutable", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task App_files_are_compressed_and_api_answers_are_not()
    {
        using var client = Client();
        client.DefaultRequestHeaders.Add("Accept-Encoding", "br");

        Assert.Equal("br", Assert.Single((await client.GetAsync("/main-OXLGRV36.js")).Content.Headers.ContentEncoding));
        Assert.Empty((await client.GetAsync("/api/v1/branding/public")).Content.Headers.ContentEncoding);
    }

    [Theory]
    [InlineData("/appsettings.json")]
    [InlineData("/appsettings.Development.json")]
    [InlineData("/web.config")]
    [InlineData("/CoachHub.API.dll")]
    [InlineData("/App_Data/upload.png")]
    [InlineData("/webapp/index.html")]
    [InlineData("/.env")]
    [InlineData("/%2e%2e/appsettings.json")]
    [InlineData("/..%2fappsettings.json")]
    [InlineData("/..%5cappsettings.json")]
    [InlineData("/%2e%2e%2fApp_Data/upload.png")]
    [InlineData("/main-GONE1234.js")]
    public async Task Nothing_outside_the_app_folder_is_reachable(string path)
    {
        using var client = Client();
        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/v1/unknown")]
    [InlineData("/API/v1/unknown")]
    [InlineData("/api/v1/realtime/unknown")]
    [InlineData("/health/unknown")]
    [InlineData("/.well-known/acme-challenge/token")]
    public async Task Unknown_api_addresses_stay_404_with_the_strict_policy(string path)
    {
        using var client = Client();
        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(Page, await response.Content.ReadAsStringAsync());
        Assert.Equal("default-src 'none'; frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task The_api_answers_as_before_beside_the_app()
    {
        using var client = Client();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/clients")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/realtime")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.GetAsync("/api/v1/auth/login")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/login", null)).StatusCode);
    }

    private HttpClient Client() => _site.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private void Write(string path, string content)
    {
        var file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    public void Dispose()
    {
        _site.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}
