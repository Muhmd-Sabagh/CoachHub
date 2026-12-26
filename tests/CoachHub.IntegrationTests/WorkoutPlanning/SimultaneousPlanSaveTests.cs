using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.DietPlanning;
using CoachHub.Application.Nutrition;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.Training;
using CoachHub.Application.WorkoutPlanning;
using CoachHub.Domain.DietPlanning;
using CoachHub.Domain.Nutrition;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;

namespace CoachHub.IntegrationTests.WorkoutPlanning;

/// <summary>Coaches who save different plans at the same moment don't refuse each other (QA, 2026-12-26).</summary>
public sealed class SimultaneousPlanSaveTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private const int Coaches = 8;
    private const int Rounds = 5;

    [Fact]
    public async Task Coaches_save_their_own_workout_plans_in_place()
    {
        var category = await CategoryAsync("exercise-categories");
        using var admin = factory.CreateAdminClient();
        var exercise = await ReadAsync<ExerciseResponse>(await admin.PostAsJsonAsync("/api/v1/training/exercises",
            new ExerciseInput("Simultaneous press", null, category, null, null, PrimaryMuscleGroupId: TestWorkouts.Chest)));
        WorkoutPlanInput Input() => new("Plan", null, null, [], Enumerable.Range(0, 4).Select(day => new WorkoutDayInput(Guid.NewGuid(), $"Day {day}", null, null, null, day,
            Enumerable.Range(0, 5).Select(x => new WorkoutExerciseInput(Guid.NewGuid(), exercise.Id, x, null, TestWorkouts.Sets(3, 8))).ToArray())).ToArray());
        await SaveTogetherAsync<WorkoutPlanResponse>("workout-plans", Input, x => x.Id);
    }

    [Fact]
    public async Task Coaches_save_their_own_diet_plans_in_place()
    {
        var category = await CategoryAsync("food-categories");
        using var admin = factory.CreateAdminClient();
        var food = await ReadAsync<FoodResponse>(await admin.PostAsJsonAsync("/api/v1/nutrition/foods",
            new FoodInput("Simultaneous rice", null, category, FoodBaseUnit.Gram, 130, 3, 28, 0, null)));
        DietPlanInput Input() => new("Plan", null, null, [], [new(Guid.NewGuid(), "Day", null, 0, true, null,
            Enumerable.Range(0, 4).Select(meal => new MealInput(Guid.NewGuid(), $"Meal {meal}", null, meal, null,
                Enumerable.Range(0, 4).Select(x => new MealFoodItemInput(Guid.NewGuid(), food.Id, 100, x, null)).ToArray(), MealType.Lunch)).ToArray(), [])]);
        await SaveTogetherAsync<DietPlanResponse>("diet-plans", Input, x => x.Id);
    }

    private async Task SaveTogetherAsync<T>(string path, Func<object> input, Func<T, Guid> id)
    {
        var plans = new List<(HttpClient Http, Guid Id)>();
        for (var i = 0; i < Coaches; i++)
        {
            var coach = factory.CreateCoachClient(await factory.CreateCoachAsync());
            plans.Add((coach, id(await ReadAsync<T>(await coach.PostAsJsonAsync($"/api/v1/{path}", input())))));
        }
        var statuses = new List<HttpStatusCode>();
        for (var round = 0; round < Rounds; round++)
            statuses.AddRange((await Task.WhenAll(plans.Select(plan => Task.Run(() =>
                plan.Http.PutAsJsonAsync($"/api/v1/{path}/{plan.Id}/revisions/current", input()))))).Select(x => x.StatusCode));
        Assert.Equal([$"OK {Coaches * Rounds}"], statuses.GroupBy(x => x).Select(x => $"{x.Key} {x.Count()}"));

        // New versions, new plans and deletions beside them.
        var mixed = await Task.WhenAll(Enumerable.Range(0, Rounds).SelectMany(_ => plans.Select((plan, index) => Task.Run(async () => index switch
        {
            0 or 1 => await plan.Http.PostAsJsonAsync($"/api/v1/{path}", input()),
            2 or 3 => await plan.Http.DeleteAsync($"/api/v1/{path}/{id(await ReadAsync<T>(await plan.Http.PostAsJsonAsync($"/api/v1/{path}", input())))}"),
            4 or 5 => await plan.Http.PostAsJsonAsync($"/api/v1/{path}/{id(await ReadAsync<T>(await plan.Http.PostAsJsonAsync($"/api/v1/{path}", input())))}/revisions", input()),
            _ => await plan.Http.PutAsJsonAsync($"/api/v1/{path}/{id(await ReadAsync<T>(await plan.Http.PostAsJsonAsync($"/api/v1/{path}", input())))}/revisions/current", input())
        }))));
        Assert.All(mixed, response => Assert.True(response.IsSuccessStatusCode, response.StatusCode.ToString()));
    }

    private async Task<Guid> CategoryAsync(string kind)
    {
        using var admin = factory.CreateAdminClient();
        return (await ReadAsync<BilingualReferenceResponse>(await admin.PostAsJsonAsync($"/api/v1/reference-data/{kind}",
            new BilingualReferenceInput("Simultaneous", null)))).Id;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
