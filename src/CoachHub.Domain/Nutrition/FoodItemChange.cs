using CoachHub.Domain.Common;

namespace CoachHub.Domain.Nutrition;

/// <summary>What a coach changed on a default food; every other field keeps following the platform's food.</summary>
[Flags]
public enum FoodFields
{
    None = 0,
    NameEn = 1 << 0,
    NameAr = 1 << 1,
    Category = 1 << 2,
    /// <summary>
    /// What the food is measured in and all its nutrients, kept together: a coach's calories never mix with the
    /// platform's protein.
    /// </summary>
    Nutrition = 1 << 3,
    ServingSize = 1 << 4,
    Media = 1 << 5,
    IsActive = 1 << 6,
    /// <summary>The coach's own units and unit values, which are <see cref="FoodUnit"/> rows.</summary>
    Units = 1 << 7
}

/// <summary>
/// A coach's version of a default food (D8, P28): one row per coach and food that holds only the changed fields,
/// with the nutrition as one group.
/// The food keeps its id, so plans, diaries and preferences point at one food whoever reads it.
/// <see cref="Changed"/> tells an emptied field from an unchanged one.
/// </summary>
public sealed class FoodItemChange : Entity, ITenantOwned
{
    private FoodItemChange() { }

    public Guid CoachId { get; private set; }
    public Guid FoodItemId { get; private set; }
    public FoodFields Changed { get; private set; }
    public string? NameEn { get; private set; }
    public string? NameAr { get; private set; }
    public Guid? FoodCategoryId { get; private set; }
    public FoodBaseUnit? BaseUnit { get; private set; }
    public string? PieceNameEn { get; private set; }
    public string? PieceNameAr { get; private set; }
    public decimal? ServingSize { get; private set; }
    public decimal? CaloriesPer100 { get; private set; }
    public decimal? ProteinPer100 { get; private set; }
    public decimal? CarbohydratesPer100 { get; private set; }
    public decimal? FatPer100 { get; private set; }
    public decimal? FiberPer100 { get; private set; }
    public decimal? SugarPer100 { get; private set; }
    public decimal? SodiumMgPer100 { get; private set; }
    public Guid? MediaId { get; private set; }
    public bool? IsActive { get; private set; }

    internal static FoodItemChange Create(Guid coachId, Guid foodItemId) =>
        new() { CoachId = TenantKey.Required(coachId), FoodItemId = foodItemId };

    /// <summary>Keeps the fields where the wanted food differs from the default one, and forgets the rest.</summary>
    internal void Record(FoodItem original, FoodItem wanted, bool ownUnits)
    {
        Changed = ownUnits ? FoodFields.Units : FoodFields.None;
        NameEn = Keep(FoodFields.NameEn, original.NameEn, wanted.NameEn);
        NameAr = Keep(FoodFields.NameAr, original.NameAr, wanted.NameAr);
        FoodCategoryId = Keep<Guid?>(FoodFields.Category, original.FoodCategoryId, wanted.FoodCategoryId);
        ServingSize = Keep<decimal?>(FoodFields.ServingSize, original.ServingSize, wanted.ServingSize);
        var nutrition = SameNutrition(original, wanted) ? null : wanted;
        if (nutrition is not null) Changed |= FoodFields.Nutrition;
        BaseUnit = nutrition?.BaseUnit;
        PieceNameEn = nutrition?.PieceNameEn;
        PieceNameAr = nutrition?.PieceNameAr;
        CaloriesPer100 = nutrition?.CaloriesPer100;
        ProteinPer100 = nutrition?.ProteinPer100;
        CarbohydratesPer100 = nutrition?.CarbohydratesPer100;
        FatPer100 = nutrition?.FatPer100;
        FiberPer100 = nutrition?.FiberPer100;
        SugarPer100 = nutrition?.SugarPer100;
        SodiumMgPer100 = nutrition?.SodiumMgPer100;
        MediaId = Keep(FoodFields.Media, original.MediaId, wanted.MediaId);
        IsActive = Keep<bool?>(FoodFields.IsActive, original.IsActive, wanted.IsActive);
    }

    private static bool SameNutrition(FoodItem a, FoodItem b) =>
        (a.BaseUnit, a.PieceNameEn, a.PieceNameAr) == (b.BaseUnit, b.PieceNameEn, b.PieceNameAr) &&
        (a.CaloriesPer100, a.ProteinPer100, a.CarbohydratesPer100, a.FatPer100) == (b.CaloriesPer100, b.ProteinPer100, b.CarbohydratesPer100, b.FatPer100) &&
        (a.FiberPer100, a.SugarPer100, a.SodiumMgPer100) == (b.FiberPer100, b.SugarPer100, b.SodiumMgPer100);

    internal T Pick<T>(FoodFields field, T changed, T original) => Changed.HasFlag(field) ? changed : original;

    private T? Keep<T>(FoodFields field, T original, T wanted)
    {
        if (EqualityComparer<T>.Default.Equals(original, wanted)) return default;
        Changed |= field;
        return wanted;
    }
}
