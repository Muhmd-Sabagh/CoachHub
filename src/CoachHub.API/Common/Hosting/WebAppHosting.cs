using System.Text.RegularExpressions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace CoachHub.API.Common.Hosting;

/// <summary>
/// Serves the built Angular app from the API, for hosts that run one site. The deploy package puts the browser build,
/// and nothing else, in the <see cref="Folder"/> folder next to the API; only that folder is ever read, so settings,
/// assemblies and uploads stay out of reach. Without the folder (development, or a separate web host) nothing is
/// served. Unknown addresses under <c>/api</c> and <c>/health</c> stay 404; the app's own routes get its index page.
/// </summary>
public static partial class WebAppHosting
{
    public const string Folder = "webapp";
    private const string IndexPage = "/index.html";

    /// <summary>
    /// The app's own policy; API responses keep the strict one. Scripts come from this site only. Angular and the
    /// coach's brand colours write inline styles, the fonts are Google's, and images, videos and PDFs are fetched with
    /// the session and shown from blob addresses.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
        "font-src 'self' https://fonts.gstatic.com; img-src 'self' blob: data:; media-src 'self' blob:; " +
        "frame-src 'self' blob:; object-src blob:; connect-src 'self'; base-uri 'self'; form-action 'self'; " +
        "frame-ancestors 'none'";

    public static void UseWebApp(this WebApplication app)
    {
        var root = Path.Combine(app.Environment.ContentRootPath, Folder);
        if (!File.Exists(root + IndexPage)) return;

        var files = new PhysicalFileProvider(root);
        app.Lifetime.ApplicationStopped.Register(files.Dispose);

        // Compression covers the app's public files only, never API answers.
        app.UseWhen(context => !IsReserved(context.Request.Path), site =>
        {
            site.UseResponseCompression();
            site.Use((context, next) =>
            {
                if (IsAppRoute(context)) context.Request.Path = IndexPage;
                return next(context);
            });
            site.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = files,
                OnPrepareResponse = result => SetHeaders(result.Context.Response, result.File.Name)
            });
        });
    }

    /// <summary>
    /// Addresses the API or the host owns (<c>/.well-known</c>: certificate checks). They never get the app's page.
    /// </summary>
    private static bool IsReserved(PathString path) =>
        path.StartsWithSegments("/api") || path.StartsWithSegments("/health") || path.StartsWithSegments("/openapi")
        || path.StartsWithSegments("/.well-known");

    /// <summary>A page address such as <c>/clients/5</c>; a missing file (<c>/main-OLD.js</c>) stays 404.</summary>
    private static bool IsAppRoute(HttpContext context) =>
        (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
        && !Path.HasExtension(context.Request.Path.Value);

    private static void SetHeaders(HttpResponse response, string fileName)
    {
        response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
        // A hashed name changes with its content; everything else, above all the index page, is checked every time.
        response.Headers[HeaderNames.CacheControl] =
            HashedName().IsMatch(fileName) ? "public, max-age=31536000, immutable" : "no-cache";
    }

    [GeneratedRegex(@"-[A-Za-z0-9_-]{8}\.[a-z0-9]+$")]
    private static partial Regex HashedName();
}
