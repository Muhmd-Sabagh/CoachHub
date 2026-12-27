using System.Net.Http.Json;
using CoachHub.Application.Training;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.WorkoutPlanning;

namespace CoachHub.IntegrationTests.Training;

/// <summary>On SQL Server, where the muscle groups are seeded: a legacy category that names one gives the primary muscle.</summary>
public sealed class LegacyExerciseMusclesTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    [Fact]
    public async Task A_category_named_like_a_muscle_group_becomes_the_primary_muscle()
    {
        using var admin = factory.CreateAdminClient();
        var response = await admin.PostAsJsonAsync("/api/v1/training/exercises/legacy-import", new[]
        {
            new LegacyExerciseImportRow(910001, "Front lunge", null, null, null, null, "Quadriceps"),
            new LegacyExerciseImportRow(910002, "Rowing machine", null, null, null, null, "Cardio"),
        });
        response.EnsureSuccessStatusCode();
        var rows = (await response.Content.ReadFromJsonAsync<LegacyExerciseImportResult>())!.Rows;

        Assert.Equal(TestWorkouts.Quadriceps, await MuscleAsync(rows[0]));
        Assert.Null(await MuscleAsync(rows[1]));

        async Task<Guid?> MuscleAsync(LegacyExerciseImportRowResult row) =>
            (await admin.GetFromJsonAsync<ExerciseResponse>($"/api/v1/training/exercises/{row.ExerciseId}"))!.PrimaryMuscleGroupId;
    }
}
