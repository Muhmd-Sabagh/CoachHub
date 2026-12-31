using System.Net;
using System.Text.RegularExpressions;
using CoachHub.Application.Auth;
using CoachHub.IntegrationTests.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Security;

/// <summary>
/// The platform boundary (P25): an administrator manages coaches and the platform, and is refused everywhere a coach
/// works with clients. The addresses come from the running application, so a new one is covered from the start.
/// </summary>
public sealed partial class AdministratorSurfaceTests(CoachHubApiFactory factory) : IClassFixture<CoachHubApiFactory>
{
    /// <summary>
    /// What an administrator reaches together with coaches, or with everyone. Each of these shows an administrator
    /// platform rows or their own account only. Add a controller here only when that is true of it; anything about a
    /// client belongs under <see cref="AuthPolicies.CoachOnly"/>.
    /// </summary>
    private static readonly HashSet<string> SharedWithAdministrators =
    [
        // Platform catalogs: the default entries.
        "Foods", "Exercises", "FitnessTests", "FoodCategories", "ExerciseCategories", "Currencies", "Equipment", "MuscleGroups",
        // What administrators did, and the platform's settings and media.
        "Audit", "Settings", "Branding", "Media",
        // The signed-in person's own account.
        "Auth", "Me", "Inbox",
    ];

    [Fact]
    public void Every_endpoint_chooses_who_may_use_it_and_the_shared_ones_are_pinned()
    {
        var unclear = Endpoints().Where(x => x.Policies.Length == 0 && !x.Anonymous).Select(x => x.Name).ToArray();
        Assert.True(unclear.Length == 0, "Choose an AuthPolicies policy for: " + string.Join(", ", unclear));

        var shared = Endpoints()
            .Where(x => !x.Anonymous && !x.Policies.Any(policy => policy is AuthPolicies.AdminOnly or AuthPolicies.CoachOnly or AuthPolicies.ClientOnly))
            .Select(x => x.Controller).Distinct().Order();
        Assert.Equal(string.Join(", ", SharedWithAdministrators.Order()), string.Join(", ", shared));
    }

    [Fact]
    public async Task An_administrator_is_refused_at_every_address_about_clients()
    {
        using var admin = factory.CreateAdminClient();
        var closed = Endpoints()
            .Where(x => x.Policies.Any(policy => policy is AuthPolicies.CoachOnly or AuthPolicies.ClientOnly)).ToArray();
        Assert.True(closed.Length > 150, $"Only {closed.Length} addresses found.");

        var reached = new List<string>();
        foreach (var endpoint in closed)
        {
            var path = RouteParameter().Replace(endpoint.Route, match => match.Value.Contains(":int", StringComparison.Ordinal) ? "1" : Guid.NewGuid().ToString());
            using var response = await admin.SendAsync(new HttpRequestMessage(new HttpMethod(endpoint.Method), "/" + path));
            if (response.StatusCode != HttpStatusCode.Forbidden)
                reached.Add($"{endpoint.Method} {endpoint.Route}: {(int)response.StatusCode}");
        }
        Assert.True(reached.Count == 0, "An administrator reaches: " + string.Join("; ", reached));
    }

    [Fact]
    public void Everything_addressed_by_a_client_is_closed_to_administrators()
    {
        var open = Endpoints()
            .Where(x => x.Route.Contains("clientId", StringComparison.OrdinalIgnoreCase) || x.Route.Contains("/clients", StringComparison.Ordinal))
            .Where(x => !x.Policies.Contains(AuthPolicies.CoachOnly))
            .Select(x => $"{x.Method} {x.Route}").ToArray();
        Assert.True(open.Length == 0, "Use AuthPolicies.CoachOnly for: " + string.Join("; ", open));
    }

    private sealed record Address(string Name, string Controller, string Method, string Route, string[] Policies, bool Anonymous);

    private Address[] Endpoints() => factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
        .OfType<RouteEndpoint>()
        .Where(x => x.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
        .SelectMany(x =>
        {
            var action = x.Metadata.GetRequiredMetadata<ControllerActionDescriptor>();
            var policies = x.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).OfType<string>().ToArray();
            return x.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods.Select(method => new Address(
                $"{action.ControllerName}.{action.ActionName}", action.ControllerName, method, x.RoutePattern.RawText!.TrimStart('/'),
                policies, x.Metadata.GetMetadata<IAllowAnonymous>() is not null));
        })
        .ToArray();

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteParameter();
}
