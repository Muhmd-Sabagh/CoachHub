using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.DietPlanning;
using CoachHub.Application.FoodTracking;
using CoachHub.Application.Nutrition;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.SavedPlans;
using CoachHub.Application.Training;
using CoachHub.Application.WorkoutTracking;
using CoachHub.Domain.Nutrition;
using CoachHub.Domain.Training;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.WorkoutPlanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Tenancy;

/// <summary>
/// P28 on SQL Server: a coach's version of a default food or exercise (D8). It counts everywhere for that coach and
/// their clients, nobody else sees it, and only the changed fields are stored.
/// </summary>
public sealed class CoachCatalogTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task A_changed_default_food_counts_everywhere_for_that_coach_and_nowhere_else()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var admin = factory.CreateAdminClient();
        var coachId = await factory.CreateCoachAsync();
        var coach = factory.CreateCoachClient(coachId);
        var other = factory.CreateCoachClient(await factory.CreateCoachAsync());
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Eater " + tag, null, null, null)));
        var portal = factory.CreateClientAreaClient(coachId, client.Id);
        var input = Food("Rice " + tag, await CategoryAsync(admin)) with { NameAr = "أرز", FiberPer100 = 2, Units = [new(null, "cup", "كوب", 80)] };
        var food = await ReadAsync<FoodResponse>(await admin.PostAsJsonAsync(Foods, input));
        var cup = food.Units.Single().Id;
        var plan = await ReadAsync<DietPlanResponse>(await coach.PostAsJsonAsync("/api/v1/diet-plans", Diet(client.Id, food.Id, 2, cup, tag)));
        Assert.Equal(160m, plan.Totals.Calories);

        // The coach renames it, corrects the calories, empties two fields, resizes the cup and adds a unit.
        var changed = await ReadAsync<FoodResponse>(await coach.PutAsJsonAsync($"{Foods}/{food.Id}", input with
        {
            NameEn = "Basmati " + tag, NameAr = null, FiberPer100 = null, CaloriesPer100 = 200,
            Units = [new(cup, "cup", "كوب", 100), new(null, "bowl", null, 250)]
        }));
        Assert.Equal((food.Id, true, false, "Basmati " + tag, 200m), (changed.Id, changed.IsChanged, changed.IsCustom, changed.NameEn, changed.CaloriesPer100));
        Assert.Null(changed.NameAr);
        Assert.Null(changed.FiberPer100);
        Assert.Equal([("cup", 100m, true), ("bowl", 250m, false)], changed.Units.Select(x => (x.NameEn, x.BaseQuantity, x.IsDefault)));
        Assert.Equal(cup, changed.Units[0].Id);
        var bowl = changed.Units[1].Id;

        // Search, sorting and filters use the coach's values; the other coach and the administrator see the default.
        Assert.Equal(food.Id, Assert.Single((await ListAsync(coach, $"searchTerm=Basmati {tag}&sortBy=calories")).Items).Id);
        Assert.Empty((await ListAsync(coach, $"searchTerm=Rice {tag}")).Items);
        Assert.Equal(food.Id, Assert.Single((await ListAsync(coach, $"searchTerm={tag}&scope=Changed")).Items).Id);
        foreach (var http in new[] { other, admin })
        {
            var seen = Assert.Single((await ListAsync(http, $"searchTerm={tag}")).Items);
            Assert.Equal(("Rice " + tag, 100m, false), (seen.NameEn, seen.CaloriesPer100, seen.IsChanged));
            Assert.Equal(80m, Assert.Single(seen.Units).BaseQuantity);
        }
        Assert.Empty((await ListAsync(other, $"searchTerm={tag}&scope=Changed")).Items);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.DeleteAsync($"{Foods}/{food.Id}/changes")).StatusCode);

        // The plan, the plan list, and the client's day and food search follow: 2 cups × 100 g × 200 kcal.
        plan = (await coach.GetFromJsonAsync<DietPlanResponse>($"/api/v1/diet-plans/{plan.Id}"))!;
        Assert.Equal((400m, "Basmati " + tag), (plan.Totals.Calories, plan.Variants[0].Meals[0].FoodItems[0].FoodNameEn));
        Assert.Equal(400m, Assert.Single((await SavedAsync(coach, $"planName={tag}&minCalories=399")).Items).TotalCalories);
        var day = (await portal.GetFromJsonAsync<NutritionDayResponse>($"/api/v1/me/nutrition/days/{Today:yyyy-MM-dd}"))!;
        Assert.Equal("Basmati " + tag, day.Plan!.Meals[0].Foods[0].NameEn);
        Assert.Equal("Basmati " + tag, Assert.Single((await portal.GetFromJsonAsync<PagedResult<FoodResponse>>($"/api/v1/me/nutrition/foods?searchTerm={tag}"))!.Items).NameEn);

        // Another coach changes the same food; then the administrator corrects it. Each keeps their own version, the
        // rest follows the correction, and the nutrition moves as one group.
        await ReadAsync<FoodResponse>(await other.PutAsJsonAsync($"{Foods}/{food.Id}", input with { NameAr = "رز", Units = [new(cup, "cup", "كوب", 80)] }));
        await ReadAsync<FoodResponse>(await admin.PutAsJsonAsync($"{Foods}/{food.Id}", input with
        { NameEn = "White rice " + tag, ProteinPer100 = 9, ServingSize = 60, Units = [new(cup, "cup", "كوب", 85)] }));
        changed = (await coach.GetFromJsonAsync<FoodResponse>($"{Foods}/{food.Id}"))!;
        Assert.Equal(("Basmati " + tag, 5m, 200m, 60m, 100m), (changed.NameEn, changed.ProteinPer100, changed.CaloriesPer100, changed.ServingSize, changed.Units[0].BaseQuantity));
        var others = (await other.GetFromJsonAsync<FoodResponse>($"{Foods}/{food.Id}"))!;
        Assert.Equal(("White rice " + tag, "رز", 9m, 100m, 85m), (others.NameEn, others.NameAr, others.ProteinPer100, others.CaloriesPer100, others.Units[0].BaseQuantity));
        await ReadAsync<FoodResponse>(await other.DeleteAsync($"{Foods}/{food.Id}/changes"));
        // What it is measured in, and deleting it, would break the coach's version.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{Foods}/{food.Id}", input with { BaseUnit = FoodBaseUnit.Milliliter })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"{Foods}/{food.Id}")).StatusCode);

        // A default unit can't be removed; the coach's own can, unless a plan uses it.
        Assert.Equal(HttpStatusCode.BadRequest, (await coach.PutAsJsonAsync($"{Foods}/{food.Id}", input with { Units = [] })).StatusCode);
        var withBowl = await ReadAsync<DietPlanResponse>(await coach.PostAsJsonAsync("/api/v1/diet-plans", Diet(null, food.Id, 1, bowl, "Bowl " + tag)));
        Assert.Equal(500m, withBowl.Totals.Calories);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync("/api/v1/diet-plans", Diet(null, food.Id, 1, bowl, tag))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await coach.DeleteAsync($"{Foods}/{food.Id}/changes")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await coach.DeleteAsync($"/api/v1/diet-plans/{withBowl.Id}")).StatusCode);

        // Going back shows today's default and leaves nothing stored.
        var original = await ReadAsync<FoodResponse>(await coach.DeleteAsync($"{Foods}/{food.Id}/changes"));
        Assert.Equal(("White rice " + tag, 100m, false), (original.NameEn, original.CaloriesPer100, original.IsChanged));
        Assert.Equal(85m, Assert.Single(original.Units).BaseQuantity);
        Assert.Equal((0, 1), await StoredFoodRowsAsync(food.Id));
        Assert.Equal(HttpStatusCode.NoContent, (await coach.DeleteAsync($"/api/v1/diet-plans/{plan.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Foods}/{food.Id}")).StatusCode);
    }

    [Fact]
    public async Task Hiding_a_default_food_stores_one_row_and_saving_the_default_values_stores_none()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var admin = factory.CreateAdminClient();
        var coachId = await factory.CreateCoachAsync();
        var coach = factory.CreateCoachClient(coachId);
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Eater " + tag, null, null, null)));
        var portal = factory.CreateClientAreaClient(coachId, client.Id);
        var input = Food("Offal " + tag, await CategoryAsync(admin)) with { Units = [new(null, "slice", null, 30)] };
        var food = await ReadAsync<FoodResponse>(await admin.PostAsJsonAsync(Foods, input));
        var same = input with { Units = [new(food.Units.Single().Id, "slice", null, 30)] };

        Assert.False((await ReadAsync<FoodResponse>(await coach.PutAsJsonAsync($"{Foods}/{food.Id}", same))).IsChanged);
        Assert.Equal((0, 1), await StoredFoodRowsAsync(food.Id));

        await ReadAsync<FoodResponse>(await coach.PutAsJsonAsync($"{Foods}/{food.Id}", same with { IsActive = false }));
        Assert.Equal((1, 1), await StoredFoodRowsAsync(food.Id));
        Assert.Empty((await portal.GetFromJsonAsync<PagedResult<FoodResponse>>($"/api/v1/me/nutrition/foods?searchTerm={tag}"))!.Items);
        Assert.Empty((await ListAsync(coach, $"searchTerm={tag}&isActive=true")).Items);
        Assert.Single((await ListAsync(admin, $"searchTerm={tag}&isActive=true")).Items);

        await ReadAsync<FoodResponse>(await coach.PutAsJsonAsync($"{Foods}/{food.Id}", same));
        Assert.Equal((0, 1), await StoredFoodRowsAsync(food.Id));
    }

    [Fact]
    public async Task A_transferred_plan_keeps_the_previous_coachs_unit()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var admin = factory.CreateAdminClient();
        var coach = factory.CreateCoachClient(await factory.CreateCoachAsync());
        var nextId = await factory.CreateCoachAsync();
        var next = factory.CreateCoachClient(nextId);
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Mover " + tag, null, null, null)));
        var input = Food("Oats " + tag, await CategoryAsync(admin));
        var food = await ReadAsync<FoodResponse>(await admin.PostAsJsonAsync(Foods, input));
        var changed = await ReadAsync<FoodResponse>(await coach.PutAsJsonAsync($"{Foods}/{food.Id}",
            input with { CaloriesPer100 = 300, Units = [new(null, "scoop", null, 50)] }));
        var scoop = changed.Units.Single().Id;
        var plan = await ReadAsync<DietPlanResponse>(await coach.PostAsJsonAsync("/api/v1/diet-plans", Diet(client.Id, food.Id, 2, scoop, tag)));
        await factory.TransferClientAsync(client.Id, nextId);

        // The amount stays 2 scoops of 50 g; the food's figures are the new coach's, here the default's.
        var moved = (await next.GetFromJsonAsync<DietPlanResponse>($"/api/v1/diet-plans/{plan.Id}"))!;
        Assert.Equal((100m, "scoop"), (moved.Totals.Calories, moved.Variants[0].Meals[0].FoodItems[0].UnitLabel));
        Assert.Equal(100m, Assert.Single((await SavedAsync(next, $"clientId={client.Id}")).Items).TotalCalories);
        Assert.Empty((await next.GetFromJsonAsync<FoodResponse>($"{Foods}/{food.Id}"))!.Units);
        // The new coach can still save the plan, but not use that unit elsewhere.
        var edit = Diet(client.Id, food.Id, 3, scoop, tag) with { BaseVersionNumber = moved.Revision.VersionNumber };
        Assert.Equal(150m, (await ReadAsync<DietPlanResponse>(await next.PutAsJsonAsync($"/api/v1/diet-plans/{plan.Id}/revisions/current", edit))).Totals.Calories);
        Assert.Equal(HttpStatusCode.BadRequest, (await next.PostAsJsonAsync("/api/v1/diet-plans", Diet(null, food.Id, 1, scoop, tag))).StatusCode);
    }

    [Fact]
    public async Task A_changed_default_exercise_counts_everywhere_for_that_coach_and_nowhere_else()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var admin = factory.CreateAdminClient();
        var coachId = await factory.CreateCoachAsync();
        var coach = factory.CreateCoachClient(coachId);
        var other = factory.CreateCoachClient(await factory.CreateCoachAsync());
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Lifter " + tag, null, null, null)));
        var portal = factory.CreateClientAreaClient(coachId, client.Id);
        var category = (await ReadAsync<BilingualReferenceResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/exercise-categories",
            new BilingualReferenceInput("Moves " + tag, null, true)))).Id;
        var rope = (await ReadAsync<BilingualReferenceResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/equipment",
            new BilingualReferenceInput("Rope " + tag, null, true)))).Id;
        var input = new ExerciseInput("Press " + tag, "ضغط", category, null, null, Difficulty: ExerciseDifficulty.Beginner,
            PrimaryMuscleGroupId: TestWorkouts.Chest, SecondaryMuscleGroupIds: [TestWorkouts.Triceps], InstructionsEn: "Push.");
        var exercise = await ReadAsync<ExerciseResponse>(await admin.PostAsJsonAsync(Exercises, input));

        var changed = await ReadAsync<ExerciseResponse>(await coach.PutAsJsonAsync($"{Exercises}/{exercise.Id}", input with
        {
            NameEn = "Dip " + tag, InstructionsEn = null, Difficulty = null, PrimaryMuscleGroupId = TestWorkouts.Triceps,
            SecondaryMuscleGroupIds = [TestWorkouts.Glutes], EquipmentIds = [rope]
        }));
        Assert.Equal((exercise.Id, true, "Dip " + tag, "ضغط"), (changed.Id, changed.IsChanged, changed.NameEn, changed.NameAr));
        Assert.Null(changed.InstructionsEn);
        Assert.Null(changed.Difficulty);
        Assert.Equal([TestWorkouts.Glutes], changed.SecondaryMuscleGroupIds!);
        Assert.Equal([rope], changed.EquipmentIds!);

        // Filters follow the coach's muscles, equipment and difficulty.
        Assert.Single((await ListExercisesAsync(coach, $"searchTerm=Dip {tag}&muscleGroupId={TestWorkouts.Glutes}&equipmentId={rope}&scope=Changed")).Items);
        Assert.Empty((await ListExercisesAsync(coach, $"searchTerm={tag}&muscleGroupId={TestWorkouts.Chest}")).Items);
        Assert.Empty((await ListExercisesAsync(coach, $"searchTerm={tag}&difficulty=Beginner")).Items);
        Assert.Single((await ListExercisesAsync(other, $"searchTerm=Press {tag}&muscleGroupId={TestWorkouts.Triceps}&difficulty=Beginner")).Items);
        Assert.Empty((await ListExercisesAsync(other, $"searchTerm={tag}&equipmentId={rope}")).Items);

        // The client's workout shows the coach's version.
        var session = await ReadAsync<WorkoutSessionResponse>(await portal.PostAsJsonAsync("/api/v1/me/training/sessions", new StartWorkoutInput(Today)));
        session = await ReadAsync<WorkoutSessionResponse>(await portal.PostAsJsonAsync($"/api/v1/me/training/sessions/{session.Id}/exercises",
            new AddLoggedExerciseInput(exercise.Id)));
        Assert.Equal("Dip " + tag, session.Exercises.Single().ExerciseNameEn);

        // What the coach's version uses can't be deleted, nor the exercise.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/reference-data/equipment/{rope}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"{Exercises}/{exercise.Id}")).StatusCode);

        // Saving again changes the same row, and going back removes it with its lists.
        await ReadAsync<ExerciseResponse>(await coach.PutAsJsonAsync($"{Exercises}/{exercise.Id}", input with { IsActive = false }));
        Assert.Equal((1, 0), await StoredExerciseRowsAsync(exercise.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await portal.PostAsJsonAsync($"/api/v1/me/training/sessions/{session.Id}/exercises",
            new AddLoggedExerciseInput(exercise.Id))).StatusCode);
        var original = await ReadAsync<ExerciseResponse>(await coach.DeleteAsync($"{Exercises}/{exercise.Id}/changes"));
        Assert.Equal(("Press " + tag, true, false), (original.NameEn, original.IsActive, original.IsChanged));
        Assert.Equal((0, 0), await StoredExerciseRowsAsync(exercise.Id));
    }

    [Fact]
    public async Task A_default_exercise_without_a_muscle_can_still_be_hidden()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var admin = factory.CreateAdminClient();
        var coach = await factory.CreateCoachClientAsync();
        Guid id;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
            var category = Domain.ReferenceData.ExerciseCategory.Create("Imported " + tag, null, true);
            var imported = Exercise.Create(null, new ExerciseValues("Imported " + tag, null, category.Id));
            db.AddRange(category, imported);
            await db.SaveChangesAsync();
            id = imported.Id;
        }
        var exercise = (await coach.GetFromJsonAsync<ExerciseResponse>($"{Exercises}/{id}"))!;
        var hidden = await ReadAsync<ExerciseResponse>(await coach.PutAsJsonAsync($"{Exercises}/{id}",
            new ExerciseInput(exercise.NameEn, null, exercise.ExerciseCategoryId, null, null, IsActive: false)));
        Assert.Equal((false, true), (hidden.IsActive, hidden.IsChanged));
    }

    private const string Foods = "/api/v1/nutrition/foods";
    private const string Exercises = "/api/v1/training/exercises";

    private async Task<(int Changes, int Units)> StoredFoodRowsAsync(Guid foodId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
        return (await db.Set<FoodItemChange>().CountAsync(x => x.FoodItemId == foodId), await db.Set<FoodUnit>().CountAsync(x => x.FoodItemId == foodId));
    }

    private async Task<(int Changes, int Links)> StoredExerciseRowsAsync(Guid exerciseId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
        var changes = await db.Set<ExerciseChange>().Where(x => x.ExerciseId == exerciseId).ToListAsync();
        return (changes.Count, changes.Sum(x => x.SecondaryMuscles.Count + x.Equipment.Count));
    }

    private static FoodInput Food(string name, Guid category) => new(name, null, category, FoodBaseUnit.Gram, 100, 5, 10, 2, null);

    private static DietPlanInput Diet(Guid? clientId, Guid foodId, decimal quantity, Guid? unitId, string name) => new(
        "Plan " + name, null, clientId, [],
        [new(Guid.NewGuid(), "Day", null, 0, true, null,
            [new(Guid.NewGuid(), "Lunch", null, 0, null, [new(Guid.NewGuid(), foodId, quantity, 0, null, unitId)])], [])],
        Today);

    private static async Task<Guid> CategoryAsync(HttpClient admin) => (await ReadAsync<BilingualReferenceResponse>(
        await admin.PostAsJsonAsync("/api/v1/reference-data/food-categories", new BilingualReferenceInput("Foods " + Guid.NewGuid().ToString("N")[..6], null, true)))).Id;

    private static async Task<PagedResult<FoodResponse>> ListAsync(HttpClient http, string query) =>
        (await http.GetFromJsonAsync<PagedResult<FoodResponse>>($"{Foods}?{query}"))!;

    private static async Task<PagedResult<ExerciseResponse>> ListExercisesAsync(HttpClient http, string query) =>
        (await http.GetFromJsonAsync<PagedResult<ExerciseResponse>>($"{Exercises}?{query}"))!;

    private static async Task<PagedResult<SavedPlanSummary>> SavedAsync(HttpClient http, string query) =>
        (await http.GetFromJsonAsync<PagedResult<SavedPlanSummary>>($"/api/v1/saved-plans?{query}"))!;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
