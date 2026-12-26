using System.Net.Http.Json;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Nutrition;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.Training;
using CoachHub.Domain.Nutrition;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.WorkoutPlanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Persistence;

/// <summary>Arabic spellings that people mix up find each other (the coach trial, 2026-12-26).</summary>
public sealed class SearchTextTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    [Theory]
    [InlineData("أرز", "ارز")]
    [InlineData("إآٱأ", "اااا")]
    [InlineData("قهوة على", "قهوه علي")]
    [InlineData("مُحَمَّدٌ رحمٰن", "محمد رحمن")]
    [InlineData("محـــمد", "محمد")]
    [InlineData("مؤمن هانئ جزء", "مؤمن هانئ جزء")]
    [InlineData("Brown Rice 100%", "Brown Rice 100%")]
    public async Task SQL_and_code_fold_alike(string text, string expected)
    {
        Assert.Equal(expected, SearchText.Fold(text));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
        var coachId = await factory.CreateCoachAsync(text);
        var folded = await db.Set<Domain.Coaches.Coach>().Where(x => x.Id == coachId).Select(x => SearchText.Fold(x.DisplayName)).SingleAsync();
        Assert.Equal(expected, folded);
    }

    [Fact]
    public async Task Foods_exercises_and_clients_are_found_by_either_spelling()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var admin = factory.CreateAdminClient();
        using var coach = factory.CreateCoachClient(await factory.CreateCoachAsync());
        async Task<Guid> CategoryAsync(string kind) => (await ReadAsync<BilingualReferenceResponse>(
            await admin.PostAsJsonAsync($"/api/v1/reference-data/{kind}", new BilingualReferenceInput($"{kind} {tag}", null)))).Id;
        await ReadAsync<FoodResponse>(await coach.PostAsJsonAsync("/api/v1/nutrition/foods",
            new FoodInput("Rice " + tag, $"ارز بسمتى {tag}", await CategoryAsync("food-categories"), FoodBaseUnit.Gram, 130, 3, 28, 0, null)));
        await ReadAsync<ExerciseResponse>(await coach.PostAsJsonAsync("/api/v1/training/exercises",
            new ExerciseInput("Raise " + tag, $"رفرفة أمامي {tag}", await CategoryAsync("exercise-categories"), null, null, PrimaryMuscleGroupId: TestWorkouts.Chest)));
        await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput($"أحمد فاطمة {tag}", null, null, null)));

        async Task ExpectAsync<T>(string path, params string[] terms)
        {
            foreach (var term in terms)
                Assert.True((await coach.GetFromJsonAsync<PagedResult<T>>($"/api/v1/{path}?searchTerm={Uri.EscapeDataString(term)}"))!.TotalCount == 1, term);
        }
        await ExpectAsync<FoodResponse>("nutrition/foods", $"أرز بسمتي {tag}", $"ارز بسمتى {tag}", $"أَرُز بسمتي {tag}", $"rICE {tag}");
        await ExpectAsync<ExerciseResponse>("training/exercises", $"رفرفه امامى {tag}", $"raise {tag}");
        await ExpectAsync<ClientResponse>("clients", $"احمد فاطمه {tag}", $"إحمد فاطمة {tag}");
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
