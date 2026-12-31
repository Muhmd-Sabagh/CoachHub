using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using CoachHub.Application.Auth;
using CoachHub.Application.Clients;
using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Application.PlanDelivery;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.WorkoutPlanning;
using CoachHub.Domain.Clients;
using CoachHub.Domain.PlanDelivery;
using CoachHub.Domain.WorkoutPlanning;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.ReferenceData;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Tenancy;

/// <summary>
/// Coach-as-tenant isolation (D1, §56, §62), client scoping, and transfers (D7), proven on SQL
/// Server where the global query filters and constraints actually run.
/// </summary>
public sealed class TenantIsolationTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    [Fact]
    public async Task A_coach_cannot_see_or_change_another_coachs_clients_plans_or_packages()
    {
        var coachA = await factory.CreateCoachClientAsync();
        var coachB = await factory.CreateCoachClientAsync();
        var clientOfA = await CreateClientAsync(coachA, "Isolated client");
        var planOfA = await CreateWorkoutPlanAsync(coachA, clientOfA.Id);
        var packageOfA = await CreatePackageAsync(coachA);

        var visibleToB = await coachB.GetFromJsonAsync<PagedResult<ClientResponse>>("/api/v1/clients?pageSize=100");
        Assert.DoesNotContain(visibleToB!.Items, client => client.Id == clientOfA.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await coachB.GetAsync($"/api/v1/clients/{clientOfA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await coachB.PutAsJsonAsync($"/api/v1/clients/{clientOfA.Id}",
            new ClientUpdateInput("Taken over", null, null, true))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await coachB.DeleteAsync($"/api/v1/clients/{clientOfA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await coachB.GetAsync($"/api/v1/workout-plans/{planOfA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await coachB.DeleteAsync($"/api/v1/workout-plans/{planOfA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await coachB.GetAsync($"/api/v1/reference-data/packages/{packageOfA.Id}")).StatusCode);

        var crossAssignment = await coachB.PostAsJsonAsync("/api/v1/workout-plans", WorkoutPlan(clientOfA.Id));
        Assert.Equal(HttpStatusCode.BadRequest, crossAssignment.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await coachA.GetAsync($"/api/v1/clients/{clientOfA.Id}")).StatusCode);
    }

    [Fact]
    public async Task An_administrator_sees_a_coachs_totals_and_none_of_their_clients()
    {
        var coach = await factory.CreateCoachClientAsync();
        var client = await CreateClientAsync(coach, "Unseen by admin");
        await CreateClientAsync(coach, "Unseen too");
        var plan = await CreateWorkoutPlanAsync(coach, client.Id);
        var admin = factory.CreateAdminClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/v1/clients")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"/api/v1/clients/{client.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.DeleteAsync($"/api/v1/clients/{client.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"/api/v1/workout-plans/{plan.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Mine", null, null, null))).StatusCode);

        var listed = (await admin.GetFromJsonAsync<CoachResponse>($"/api/v1/admin/coaches/{client.CoachId}"))!;
        Assert.Equal((2, 0L), (listed.ClientCount, listed.StorageBytes));
    }

    [Fact]
    public async Task The_data_layer_itself_hides_coaches_rows_from_an_administrator_and_refuses_changes()
    {
        var coach = await factory.CreateCoachClientAsync();
        var client = await CreateClientAsync(coach, "Behind the filter");
        using var scope = factory.Services.CreateScope();
        var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
        var tracked = await db.Set<Client>().SingleAsync(x => x.Id == client.Id);
        try
        {
            // Even code that forgets a policy runs under the administrator's own scope.
            http.HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", AuthRoles.Administrator)], "Test", "name", "role"))
            };
            Assert.Equal(TenantScope.Platform, scope.ServiceProvider.GetRequiredService<ICurrentUser>().Scope);
            Assert.False(await db.Set<Client>().AnyAsync());
            Assert.False(await db.Set<WorkoutPlan>().AnyAsync());
            tracked.Update("Changed by admin", null, null, true);
            await Assert.ThrowsAsync<ForbiddenException>(() => db.SaveChangesAsync());
        }
        finally
        {
            http.HttpContext = null;
        }
    }

    [Fact]
    public async Task Administrator_accounts_are_managed_apart_from_coach_and_client_logins()
    {
        var coachId = await factory.CreateCoachAsync();
        var client = await CreateClientAsync(factory.CreateCoachClient(coachId), "Has a login");
        var login = await factory.CreateSignedInAccountAsync(AuthRoles.Client, coachId, client.Id);
        var admin = factory.CreateAdminClient();
        var email = $"second.{Guid.NewGuid():N}@coachhub.test";

        var created = await admin.PostAsJsonAsync("/api/v1/accounts", new CreateAccountInput(email, null, "Second admin", "Admin-Password!123"));
        created.EnsureSuccessStatusCode();
        var accounts = (await admin.GetFromJsonAsync<AccountResponse[]>("/api/v1/accounts"))!;
        Assert.Contains(accounts, x => x.Email == email);
        Assert.DoesNotContain(accounts, x => x.Id == login.UserId);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PutAsJsonAsync($"/api/v1/accounts/{login.UserId}", new UpdateAccountInput("Taken", false))).StatusCode);
    }

    [Fact]
    public async Task The_coach_list_exports_as_csv_with_totals_and_is_audited()
    {
        var name = "Exported " + Guid.NewGuid().ToString("N")[..8];
        var coach = await factory.CreateCoachClientAsync(name);
        var client = await CreateClientAsync(coach, "Not exported");
        var admin = factory.CreateAdminClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await coach.GetAsync("/api/v1/admin/coaches/export")).StatusCode);
        var csv = await admin.GetStringAsync("/api/v1/admin/coaches/export");
        Assert.Contains(csv.Split("\r\n"), line => line.StartsWith($"{name},,Yes,1,0,,", StringComparison.Ordinal));
        Assert.DoesNotContain(client.Name, csv);
        Assert.Contains("DataExport", await admin.GetStringAsync("/api/v1/audit-entries?entityType=DataExport"));
    }

    [Fact]
    public async Task A_client_sees_only_their_own_portal_data()
    {
        var coach = await factory.CreateCoachClientAsync();
        var mine = await CreateClientAsync(coach, "Portal owner");
        var other = await CreateClientAsync(coach, "Portal neighbour");
        var portal = factory.CreateClientAreaClient(mine.CoachId, mine.Id);

        var overview = await portal.GetFromJsonAsync<API.Me.MyHomeResponse>("/api/v1/me/home");
        Assert.Equal(mine.Id, overview!.Client.Client.Id);

        Assert.Equal(HttpStatusCode.Forbidden, (await portal.GetAsync($"/api/v1/clients/{other.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await portal.GetAsync("/api/v1/clients")).StatusCode);
    }

    [Fact]
    public async Task Transfer_moves_coaching_records_and_keeps_commercial_history_with_the_selling_coach()
    {
        var coachA = await factory.CreateCoachClientAsync();
        var coachBId = await factory.CreateCoachAsync();
        var coachB = factory.CreateCoachClient(coachBId);
        var admin = factory.CreateAdminClient();
        var client = await CreateClientAsync(coachA, "Transferred client");
        var plan = await CreateWorkoutPlanAsync(coachA, client.Id);
        var delivered = await coachA.PostAsJsonAsync("/api/v1/plan-deliveries", new DeliveredPlanInput(
            client.Id, DeliveredPlanType.Workout, plan.Id, null, null, "en", DeliveryChannel.Download, null));
        Assert.Equal(HttpStatusCode.Created, delivered.StatusCode);
        var subscription = await SellSubscriptionAsync(coachA, admin, client.Id);

        Assert.Equal(coachBId, (await factory.TransferClientAsync(client.Id, coachBId)).CoachId);

        // Coaching records followed the client.
        var detail = await coachB.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{client.Id}");
        Assert.Equal(HttpStatusCode.OK, (await coachB.GetAsync($"/api/v1/workout-plans/{plan.Id}")).StatusCode);
        var deliveries = await coachB.GetFromJsonAsync<DeliveredPlanResponse[]>($"/api/v1/plan-deliveries?clientId={client.Id}");
        Assert.Single(deliveries!);

        // Commercial history stayed with the coach who sold it; the new coach starts afresh.
        Assert.DoesNotContain(detail!.Subscriptions, item => item.Id == subscription.Id);
        Assert.Equal(SubscriptionStatus.Inactive, detail.Client.SubscriptionStatus);
        Assert.Equal(HttpStatusCode.NotFound, (await coachA.GetAsync($"/api/v1/clients/{client.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await coachA.GetAsync($"/api/v1/workout-plans/{plan.Id}")).StatusCode);

        // The old coach's books protect the client from deletion by the new coach.
        Assert.Equal(HttpStatusCode.Conflict, (await coachB.DeleteAsync($"/api/v1/clients/{client.Id}")).StatusCode);
    }

    [Fact]
    public async Task Admin_created_coach_can_log_in_by_user_name_and_is_blocked_when_deactivated()
    {
        var admin = factory.CreateAdminClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var create = await admin.PostAsJsonAsync("/api/v1/admin/coaches", new CoachCreateInput(
            "Coach " + suffix, $"coach.{suffix}@coachhub.test", "coach" + suffix));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var coach = (await create.Content.ReadFromJsonAsync<CoachResponse>())!;
        Assert.Equal("coach" + suffix, coach.UserName);
        using (var scope = factory.Services.CreateScope())
        {
            // As the invitation link would (CoachPlanEndpointTests covers that).
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Infrastructure.Auth.Persistence.User>>();
            Assert.True((await users.AddPasswordAsync((await users.FindByEmailAsync(coach.Email!))!, "CoachPassword!123")).Succeeded);
        }

        var anonymous = factory.CreateClient();
        var login = await anonymous.PostAsJsonAsync("/api/v1/auth/login",
            new { login = "coach" + suffix, password = "CoachPassword!123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var result = await login.Content.ReadFromJsonAsync<Application.Auth.Login.LoginResult>();
        Assert.Equal(coach.Id, result!.CoachId);
        Assert.Contains("Coach", result.Roles);

        var settings = await factory.CreateCoachClient(coach.Id).GetFromJsonAsync<CoachHub.Application.Settings.WorkspaceSettingsResponse>("/api/v1/settings");
        Assert.Equal("Coach " + suffix, settings!.CoachName);

        (await admin.PutAsJsonAsync($"/api/v1/admin/coaches/{coach.Id}", new CoachUpdateInput("Coach " + suffix, false)))
            .EnsureSuccessStatusCode();
        var blocked = await anonymous.PostAsJsonAsync("/api/v1/auth/login",
            new { login = $"coach.{suffix}@coachhub.test", password = "CoachPassword!123" });
        Assert.Equal(HttpStatusCode.Unauthorized, blocked.StatusCode);
    }

    [Fact]
    public async Task Coaches_cannot_reach_platform_administration()
    {
        var coach = await factory.CreateCoachClientAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await coach.GetAsync("/api/v1/admin/coaches")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await coach.GetAsync("/api/v1/accounts")).StatusCode);
    }

    private static async Task<ClientResponse> CreateClientAsync(HttpClient coach, string name)
    {
        var response = await coach.PostAsJsonAsync("/api/v1/clients",
            new ClientCreateInput(name + " " + Guid.NewGuid().ToString("N")[..6], null, null, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClientResponse>())!;
    }

    private static WorkoutPlanInput WorkoutPlan(Guid? clientId) => new(
        "Plan " + Guid.NewGuid().ToString("N")[..6], null, clientId, [],
        [new WorkoutDayInput(Guid.NewGuid(), "Day 1", null, null, null, 0, [])]);

    private static async Task<WorkoutPlanResponse> CreateWorkoutPlanAsync(HttpClient coach, Guid? clientId)
    {
        var response = await coach.PostAsJsonAsync("/api/v1/workout-plans", WorkoutPlan(clientId));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WorkoutPlanResponse>())!;
    }

    private static async Task<PackageResponse> CreatePackageAsync(HttpClient coach)
    {
        var response = await coach.PostAsJsonAsync("/api/v1/reference-data/packages",
            new PackageInput("Package " + Guid.NewGuid().ToString("N"), null, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PackageResponse>())!;
    }

    private static async Task<SubscriptionResponse> SellSubscriptionAsync(HttpClient coach, HttpClient admin, Guid clientId)
    {
        var package = await CreatePackageAsync(coach);
        var currencyResponse = await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput(TestCurrencies.NextCode(), "Test currency", null));
        currencyResponse.EnsureSuccessStatusCode();
        var currency = (await currencyResponse.Content.ReadFromJsonAsync<CurrencyResponse>())!;
        var response = await coach.PostAsJsonAsync($"/api/v1/clients/{clientId}/subscriptions", new SubscriptionInput(
            package.Id, DateOnly.FromDateTime(DateTime.UtcNow), 1, 100m, currency.Id, null, 0));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SubscriptionResponse>())!;
    }
}
