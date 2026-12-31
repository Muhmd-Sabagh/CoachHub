using System.Reflection;
using CoachHub.Domain.Nutrition;
using CoachHub.Domain.Training;

namespace CoachHub.Domain.Tests.Nutrition;

/// <summary>P28: a coach's version of a default food or exercise keeps only what differs, and shows all of it.</summary>
public sealed class CoachCatalogChangeTests
{
    private static readonly Guid Coach = Guid.NewGuid();
    private static readonly Guid Category = Guid.NewGuid();
    private static readonly FoodValues Food = new("Rice", "أرز", Category, FoodBaseUnit.Gram, 100, 130, 2.7m, 28, 0.3m, 0.4m, 0.1m, 1);
    private static readonly ExerciseValues Press = new("Press", "ضغط", Category, Difficulty: ExerciseDifficulty.Beginner,
        PrimaryMuscleGroupId: Guid.NewGuid(), SecondaryMuscleGroupIds: [Guid.NewGuid()], EquipmentIds: [Guid.NewGuid()], InstructionsEn: "Push.");

    [Fact]
    public void Every_changed_food_field_is_kept_and_shown()
    {
        var food = FoodItem.Create(null, Food, [new(null, "cup", null, 80)]);
        var cup = food.Units.Single().Id;
        var values = new FoodValues("Bun", "خبز", Guid.NewGuid(), FoodBaseUnit.Piece, 1, 200, 5, 30, 4, 2, 3, 50, "bun", "قطعة", Guid.NewGuid(), false);

        var change = food.ChangeFor(Coach, null, values, [new(cup, "tray", null, 6)])!;

        var all = Enum.GetValues<FoodFields>().Aggregate((a, b) => a | b);
        Assert.Equal(all, change.Changed);
        AssertSame(FoodItem.Create(null, values), food.AsSeenBy(Coach, change));
        Assert.Equal(("tray", 6m), (food.AsSeenBy(Coach, change).FindUnit(cup)!.NameEn, food.AsSeenBy(Coach, change).BaseAmount(1, cup)));
        // The default, and what another coach sees of its units, stay as they were.
        AssertSame(FoodItem.Create(null, Food), food.AsSeenBy(Guid.NewGuid(), null));
        Assert.Equal(80m, food.AsSeenBy(Guid.NewGuid(), null).BaseAmount(1, cup));
    }

    [Fact]
    public void Only_the_changed_food_fields_are_stored_and_the_rest_follows_the_default()
    {
        var food = FoodItem.Create(null, Food);
        var change = food.ChangeFor(Coach, null, Food with { CaloriesPer100 = 140, NameAr = null }, [])!;

        // The nutrition is one group: the coach's calories keep the protein they were entered with.
        Assert.Equal((FoodFields.Nutrition | FoodFields.NameAr, 140m, 2.7m), (change.Changed, change.CaloriesPer100!.Value, change.ProteinPer100!.Value));
        Assert.Null(change.NameEn);
        Assert.Null(change.ServingSize);

        food.Update(Food with { NameEn = "White rice", CaloriesPer100 = 150, ProteinPer100 = 9, ServingSize = 60 }, []);
        var seen = food.AsSeenBy(Coach, change);
        Assert.Equal(("White rice", null, 140m, 2.7m, 60m), (seen.NameEn, seen.NameAr, seen.CaloriesPer100, seen.ProteinPer100, seen.ServingSize));

        // Taking the default's values again leaves nothing to store.
        Assert.Null(food.ChangeFor(Coach, change, Food with { NameEn = "White rice", CaloriesPer100 = 150, ProteinPer100 = 9, ServingSize = 60 }, []));
    }

    [Fact]
    public void Default_units_stay_and_custom_foods_have_no_coach_version()
    {
        var food = FoodItem.Create(null, Food, [new(null, "cup", null, 80)]);
        Assert.Throws<ArgumentException>(() => food.ChangeFor(Coach, null, Food, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => food.ChangeFor(Coach, null, Food with { CaloriesPer100 = -1 },
            [new(food.Units.Single().Id, "cup", null, 90)]));
        Assert.Single(food.Units);
        Assert.Throws<InvalidOperationException>(() => FoodItem.Create(Coach, Food).ChangeFor(Coach, null, Food, []));
    }

    [Fact]
    public void Every_changed_exercise_field_is_kept_and_shown()
    {
        var exercise = Exercise.Create(null, Press);
        var video = Guid.NewGuid();
        var values = new ExerciseValues("Dip", "غطس", Guid.NewGuid(), Guid.NewGuid(), "https://youtu.be/abc", false, ExerciseDifficulty.Advanced,
            Guid.NewGuid(), [Guid.NewGuid(), Guid.NewGuid()], [], "a", "b", "c", "d", "e", "f");

        var change = exercise.ChangeFor(Coach, null, wanted => { wanted.Update(values); wanted.ChangeVideo(video); })!;

        Assert.Equal(Enum.GetValues<ExerciseFields>().Aggregate((a, b) => a | b), change.Changed);
        var expected = Exercise.Create(null, values);
        expected.ChangeVideo(video);
        AssertSame(expected, exercise.With(change));
        Assert.Equal(values.SecondaryMuscleGroupIds, exercise.With(change).SecondaryMuscleGroupIds);
        Assert.Empty(exercise.With(change).EquipmentIds);
        AssertSame(Exercise.Create(null, Press), exercise);
    }

    [Fact]
    public void Only_the_changed_exercise_fields_are_stored_and_a_primary_muscle_is_never_secondary_too()
    {
        var exercise = Exercise.Create(null, Press);
        var glutes = Guid.NewGuid();
        var change = exercise.ChangeFor(Coach, null, wanted => wanted.Update(Press with { PrimaryMuscleGroupId = glutes }))!;
        Assert.Equal(ExerciseFields.PrimaryMuscle, change.Changed);
        Assert.Empty(change.SecondaryMuscles);

        exercise.Update(Press with { SecondaryMuscleGroupIds = [glutes], EquipmentIds = [] });
        Assert.Empty(exercise.With(change).SecondaryMuscleGroupIds);
        Assert.Empty(exercise.With(change).EquipmentIds);
        Assert.Null(exercise.ChangeFor(Coach, change, wanted => wanted.Update(Press with { SecondaryMuscleGroupIds = [glutes], EquipmentIds = [] })));
    }

    /// <summary>Compares every simple property, so a field added later can't be forgotten in the coach's version.</summary>
    private static void AssertSame<T>(T expected, T actual)
    {
        foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(x => x.Name is not ("Id" or "IsChanged") && (x.PropertyType == typeof(string) || !typeof(System.Collections.IEnumerable).IsAssignableFrom(x.PropertyType))))
            Assert.True(Equals(property.GetValue(expected), property.GetValue(actual)), property.Name);
    }
}
