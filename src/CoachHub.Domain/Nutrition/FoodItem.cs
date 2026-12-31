using System.Text.Json.Serialization;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Nutrition;

/// <summary>
/// What a food's nutrient values are measured per 100 of (§5, D3): grams, millilitres, or counted
/// pieces (a slice, a large egg, a scoop) for foods sold or eaten by the piece.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FoodBaseUnit>))]
public enum FoodBaseUnit
{
    Gram,
    Milliliter,
    Piece
}

/// <summary>
/// A food in the catalog (§5). Platform foods (no coach) are managed by administrators and visible to
/// every signed-in user; a coach's custom foods are visible to that coach and their clients only.
/// Nutrients are per 100 base units; named <see cref="Units"/> (a cup, a scoop) convert to base units.
/// </summary>
public sealed class FoodItem : Entity, ICatalogEntry
{
    public const decimal MaximumCaloriesPer100 = 15000m;
    public const decimal MaximumProteinPer100 = 5000m;
    public const decimal MaximumCarbohydratesPer100 = 5000m;
    public const decimal MaximumFatPer100 = 1000m;
    public const decimal MaximumFiberOrSugarPer100 = 5000m;
    public const decimal MaximumSodiumMgPer100 = 1_000_000m;
    public const decimal MaximumServingSize = 10000m;
    public const int MaximumUnits = 20;

    private readonly List<FoodUnit> _units = [];

    private FoodItem() { }

    /// <summary>The owning coach for a custom food; null for a platform food.</summary>
    public Guid? CoachId { get; private set; }
    public string NameEn { get; private set; } = string.Empty;
    public string? NameAr { get; private set; }
    public Guid FoodCategoryId { get; private set; }
    public FoodBaseUnit BaseUnit { get; private set; }
    /// <summary>What one piece is called ("slice", "large egg"); only for <see cref="FoodBaseUnit.Piece"/>.</summary>
    public string? PieceNameEn { get; private set; }
    public string? PieceNameAr { get; private set; }
    /// <summary>A typical serving in base units (§5), used as the default quantity.</summary>
    public decimal ServingSize { get; private set; }
    public decimal CaloriesPer100 { get; private set; }
    public decimal ProteinPer100 { get; private set; }
    public decimal CarbohydratesPer100 { get; private set; }
    public decimal FatPer100 { get; private set; }
    /// <summary>Grams of fiber per 100 base units; null when not recorded.</summary>
    public decimal? FiberPer100 { get; private set; }
    /// <summary>Grams of sugar per 100 base units; null when not recorded.</summary>
    public decimal? SugarPer100 { get; private set; }
    /// <summary>Milligrams of sodium per 100 base units; null when not recorded.</summary>
    public decimal? SodiumMgPer100 { get; private set; }
    public Guid? MediaId { get; private set; }
    public bool IsActive { get; private set; } = true;

    public IReadOnlyCollection<FoodUnit> Units => _units;
    public bool IsPlatform => CoachId is null;
    /// <summary>A default food as its coach changed it (P28); such a food is a copy that is never saved.</summary>
    public bool IsChanged { get; private set; }

    /// <summary>The short label of the base unit: "g", "ml", or the piece name.</summary>
    public string BaseUnitLabel => BaseUnit switch
    {
        FoodBaseUnit.Gram => "g",
        FoodBaseUnit.Milliliter => "ml",
        _ => PieceNameEn ?? "piece"
    };

    /// <summary>The Arabic label of the base unit: "جم", "مل", or the piece name.</summary>
    public string BaseUnitLabelAr => BaseUnit switch
    {
        FoodBaseUnit.Gram => "جم",
        FoodBaseUnit.Milliliter => "مل",
        _ => PieceNameAr ?? PieceNameEn ?? "قطعة"
    };

    public static FoodItem Create(Guid? coachId, FoodValues values, IReadOnlyCollection<FoodUnitValues>? units = null)
    {
        var food = new FoodItem { CoachId = TenantKey.Optional(coachId) };
        food.Update(values, units ?? []);
        return food;
    }

    public void Update(FoodValues values, IReadOnlyCollection<FoodUnitValues> units)
    {
        ArgumentNullException.ThrowIfNull(values);
        NameEn = Required(values.NameEn, 255, "nameEn");
        NameAr = Optional(values.NameAr, 255, "nameAr");
        if (values.FoodCategoryId == Guid.Empty)
            throw new ArgumentException("A food category is required.", "foodCategoryId");
        FoodCategoryId = values.FoodCategoryId;
        if (!Enum.IsDefined(values.BaseUnit)) throw new ArgumentException("Unknown base unit.", "baseUnit");
        BaseUnit = values.BaseUnit;
        if (BaseUnit == FoodBaseUnit.Piece)
        {
            PieceNameEn = Required(values.PieceNameEn ?? string.Empty, 50, "pieceNameEn");
            PieceNameAr = Optional(values.PieceNameAr, 50, "pieceNameAr");
        }
        else
        {
            PieceNameEn = null;
            PieceNameAr = null;
        }
        if (values.ServingSize <= 0 || values.ServingSize > MaximumServingSize)
            throw new ArgumentOutOfRangeException("servingSize", $"Serving size must be above 0 and at most {MaximumServingSize}.");
        ServingSize = values.ServingSize;
        CaloriesPer100 = Nutrient(values.CaloriesPer100, MaximumCaloriesPer100, "caloriesPer100");
        ProteinPer100 = Nutrient(values.ProteinPer100, MaximumProteinPer100, "proteinPer100");
        CarbohydratesPer100 = Nutrient(values.CarbohydratesPer100, MaximumCarbohydratesPer100, "carbohydratesPer100");
        FatPer100 = Nutrient(values.FatPer100, MaximumFatPer100, "fatPer100");
        FiberPer100 = OptionalNutrient(values.FiberPer100, MaximumFiberOrSugarPer100, "fiberPer100");
        SugarPer100 = OptionalNutrient(values.SugarPer100, MaximumFiberOrSugarPer100, "sugarPer100");
        SodiumMgPer100 = OptionalNutrient(values.SodiumMgPer100, MaximumSodiumMgPer100, "sodiumMgPer100");
        MediaId = values.MediaId;
        IsActive = values.IsActive;
        SyncUnits(units);
    }

    /// <summary>
    /// This food as a coach sees it (P28): the default food with the coach's changes and units. The result is a copy
    /// with the same id and must not be saved.
    /// </summary>
    public FoodItem AsSeenBy(Guid? coachId, FoodItemChange? change)
    {
        var seen = new FoodItem
        {
            Id = Id,
            CoachId = CoachId,
            IsChanged = change is not null,
            NameEn = change?.NameEn ?? NameEn,
            NameAr = change is null ? NameAr : change.Pick(FoodFields.NameAr, change.NameAr, NameAr),
            FoodCategoryId = change?.FoodCategoryId ?? FoodCategoryId,
            BaseUnit = change?.BaseUnit ?? BaseUnit,
            PieceNameEn = change is null ? PieceNameEn : change.Pick(FoodFields.Nutrition, change.PieceNameEn, PieceNameEn),
            PieceNameAr = change is null ? PieceNameAr : change.Pick(FoodFields.Nutrition, change.PieceNameAr, PieceNameAr),
            ServingSize = change?.ServingSize ?? ServingSize,
            CaloriesPer100 = change?.CaloriesPer100 ?? CaloriesPer100,
            ProteinPer100 = change?.ProteinPer100 ?? ProteinPer100,
            CarbohydratesPer100 = change?.CarbohydratesPer100 ?? CarbohydratesPer100,
            FatPer100 = change?.FatPer100 ?? FatPer100,
            FiberPer100 = change is null ? FiberPer100 : change.Pick(FoodFields.Nutrition, change.FiberPer100, FiberPer100),
            SugarPer100 = change is null ? SugarPer100 : change.Pick(FoodFields.Nutrition, change.SugarPer100, SugarPer100),
            SodiumMgPer100 = change is null ? SodiumMgPer100 : change.Pick(FoodFields.Nutrition, change.SodiumMgPer100, SodiumMgPer100),
            MediaId = change is null ? MediaId : change.Pick(FoodFields.Media, change.MediaId, MediaId),
            IsActive = change?.IsActive ?? IsActive
        };
        foreach (var unit in _units.Where(unit => unit.ReplacesUnitId is null).OrderBy(unit => unit.Order))
            seen._units.Add(unit.Copy(_units.SingleOrDefault(own => own.ReplacesUnitId == unit.Id && own.CoachId == coachId)));
        return seen;
    }

    /// <summary>
    /// Records a coach's version of this default food (P28) and returns it, or null when nothing differs from the
    /// default. The food itself stays as it is; only the coach's own unit rows are added, changed or removed.
    /// </summary>
    public FoodItemChange? ChangeFor(
        Guid coachId, FoodItemChange? change, FoodValues values, IReadOnlyCollection<FoodUnitValues> units)
    {
        if (!IsPlatform) throw new InvalidOperationException("Only default foods have a coach's version.");
        var wanted = AsSeenBy(coachId, change);
        wanted.Update(values, units);
        if (_units.Any(unit => unit.CoachId is null && wanted.FindUnit(unit.Id) is null))
            throw new ArgumentException("A default unit can be changed but not removed.", "units");

        _units.RemoveAll(unit => unit.CoachId == coachId && unit.ReplacesUnitId is null && wanted.FindUnit(unit.Id) is null);
        foreach (var unit in wanted._units) ChangeUnit(coachId, unit);

        change ??= FoodItemChange.Create(coachId, Id);
        change.Record(this, wanted, ownUnits: _units.Any(unit => unit.CoachId == coachId));
        return change.Changed == FoodFields.None ? null : change;
    }

    /// <summary>Removes the coach's units, for going back to the default food.</summary>
    public void RemoveUnitsOf(Guid coachId) => _units.RemoveAll(unit => unit.CoachId == coachId);

    private void ChangeUnit(Guid coachId, FoodUnit wanted)
    {
        var values = new FoodUnitValues(null, wanted.NameEn, wanted.NameAr, wanted.BaseQuantity);
        var existing = _units.SingleOrDefault(unit => unit.Id == wanted.Id);
        if (existing is { CoachId: null })
        {
            var own = _units.SingleOrDefault(unit => unit.ReplacesUnitId == existing.Id && unit.CoachId == coachId);
            if (existing.HasValues(values))
            {
                if (own is not null) _units.Remove(own);
            }
            else if (own is null) _units.Add(FoodUnit.Create(Id, coachId, values, existing.Order, replacesUnitId: existing.Id));
            else own.Update(values, existing.Order);
            return;
        }
        // The coach's own units follow the default ones, in the order given.
        if (existing is null) _units.Add(FoodUnit.Create(Id, coachId, values, MaximumUnits + wanted.Order, id: wanted.Id));
        else existing.Update(values, MaximumUnits + wanted.Order);
    }

    /// <summary>
    /// The base-unit amount of <paramref name="quantity"/> in the given unit (the base unit when null).
    /// </summary>
    public decimal BaseAmount(decimal quantity, Guid? unitId)
    {
        if (unitId is not { } id) return quantity;
        var unit = _units.SingleOrDefault(x => x.Id == id)
            ?? throw new ArgumentException("The unit does not belong to this food.", nameof(unitId));
        return quantity * unit.BaseQuantity;
    }

    public FoodUnit? FindUnit(Guid? unitId) => unitId is { } id ? _units.SingleOrDefault(x => x.Id == id) : null;

    private void SyncUnits(IReadOnlyCollection<FoodUnitValues> units)
    {
        if (units.Count > MaximumUnits) throw new ArgumentException($"At most {MaximumUnits} units.", "units");
        var names = units.Select(x => x.NameEn.Trim().ToLowerInvariant()).ToArray();
        if (names.Distinct().Count() != names.Length) throw new ArgumentException("Unit names must be unique.", "units");
        var keep = units.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToHashSet();
        if (keep.Any(id => _units.All(unit => unit.Id != id)))
            throw new ArgumentException("A unit to update does not belong to this food.", "units");
        _units.RemoveAll(unit => !keep.Contains(unit.Id));
        var order = 0;
        foreach (var values in units)
        {
            var existing = values.Id is { } id ? _units.Single(unit => unit.Id == id) : null;
            if (existing is null) _units.Add(FoodUnit.Create(Id, CoachId, values, order));
            else existing.Update(values, order);
            order++;
        }
    }

    private static decimal Nutrient(decimal value, decimal maximum, string parameterName)
    {
        if (value < 0 || value > maximum)
            throw new ArgumentOutOfRangeException(parameterName, $"Value must be between 0 and {maximum}.");
        return value;
    }

    private static decimal? OptionalNutrient(decimal? value, decimal maximum, string parameterName) =>
        value is { } amount ? Nutrient(amount, maximum, parameterName) : null;

    internal static string Required(string value, int maximumLength, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maximumLength) throw new ArgumentOutOfRangeException(parameterName);
        return normalized;
    }

    internal static string? Optional(string? value, int maximumLength, string parameterName) =>
        string.IsNullOrWhiteSpace(value) ? null : Required(value, maximumLength, parameterName);
}

/// <summary>
/// A named household or package unit of a food (§5, §8), worth <see cref="BaseQuantity"/> base units:
/// "1 cup" of oats = 80 g, "1 scoop" of whey = 30 g, "1 pack" of toast = 10 slices.
/// A default food can also carry units of a coach (P28): their own, or their version of a default unit.
/// </summary>
public sealed class FoodUnit : Entity, ICatalogEntry
{
    public const decimal MaximumBaseQuantity = 10000m;

    private FoodUnit() { }
    public Guid FoodItemId { get; private set; }
    /// <summary>The coach who owns the unit; null for a default unit.</summary>
    public Guid? CoachId { get; private set; }
    /// <summary>The default unit whose name and size this row replaces for its coach; plans keep the default unit's id.</summary>
    public Guid? ReplacesUnitId { get; private set; }
    public string NameEn { get; private set; } = string.Empty;
    public string? NameAr { get; private set; }
    public decimal BaseQuantity { get; private set; }
    public int Order { get; private set; }

    internal static FoodUnit Create(
        Guid foodItemId, Guid? coachId, FoodUnitValues values, int order, Guid? replacesUnitId = null, Guid? id = null)
    {
        var unit = new FoodUnit { Id = id ?? Guid.NewGuid(), FoodItemId = foodItemId, CoachId = coachId, ReplacesUnitId = replacesUnitId };
        unit.Update(values, order);
        return unit;
    }

    /// <summary>A copy, with the name and size of the coach's version when there is one.</summary>
    internal FoodUnit Copy(FoodUnit? version) => new()
    {
        Id = Id,
        FoodItemId = FoodItemId,
        CoachId = CoachId,
        NameEn = (version ?? this).NameEn,
        NameAr = (version ?? this).NameAr,
        BaseQuantity = (version ?? this).BaseQuantity,
        Order = Order
    };

    internal bool HasValues(FoodUnitValues values) =>
        NameEn == values.NameEn && NameAr == values.NameAr && BaseQuantity == values.BaseQuantity;

    internal void Update(FoodUnitValues values, int order)
    {
        NameEn = FoodItem.Required(values.NameEn, 50, "units.nameEn");
        NameAr = FoodItem.Optional(values.NameAr, 50, "units.nameAr");
        if (values.BaseQuantity <= 0 || values.BaseQuantity > MaximumBaseQuantity)
            throw new ArgumentOutOfRangeException("units.baseQuantity", $"A unit must be worth more than 0 and at most {MaximumBaseQuantity} base units.");
        BaseQuantity = values.BaseQuantity;
        Order = order;
    }
}

/// <summary>Everything set on a food at once.</summary>
public sealed record FoodValues(
    string NameEn,
    string? NameAr,
    Guid FoodCategoryId,
    FoodBaseUnit BaseUnit,
    decimal ServingSize,
    decimal CaloriesPer100,
    decimal ProteinPer100,
    decimal CarbohydratesPer100,
    decimal FatPer100,
    decimal? FiberPer100 = null,
    decimal? SugarPer100 = null,
    decimal? SodiumMgPer100 = null,
    string? PieceNameEn = null,
    string? PieceNameAr = null,
    Guid? MediaId = null,
    bool IsActive = true);

/// <summary>A unit to keep (with its id) or add (without one).</summary>
public sealed record FoodUnitValues(Guid? Id, string NameEn, string? NameAr, decimal BaseQuantity);

/// <summary>Maps the free-text units of the legacy catalog to typed base units (D3).</summary>
public static class LegacyFoodUnits
{
    private static readonly Dictionary<string, string> PieceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["شريحة"] = "slice",
        ["كبيره الحجم"] = "large",
        ["سكوب"] = "scoop",
        ["كوب"] = "cup",
        ["معلقه كبيره"] = "tablespoon",
        ["رشه"] = "spray",
        ["piece"] = "piece"
    };

    /// <summary>Legacy values were per 100 of the stated unit, so counted units become pieces.</summary>
    public static (FoodBaseUnit Unit, string? PieceNameEn, string? PieceNameAr) Map(string? legacyUnit)
    {
        var unit = legacyUnit?.Trim() ?? string.Empty;
        if (unit.Length == 0 || unit.Equals("gram", StringComparison.OrdinalIgnoreCase) ||
            unit.Equals("g", StringComparison.OrdinalIgnoreCase) || unit.Equals("grams", StringComparison.OrdinalIgnoreCase))
            return (FoodBaseUnit.Gram, null, null);
        if (unit is "مل" || unit.Equals("ml", StringComparison.OrdinalIgnoreCase))
            return (FoodBaseUnit.Milliliter, null, null);
        var english = PieceNames.TryGetValue(unit, out var name) ? name : "piece";
        var arabic = unit.Any(character => character is >= '؀' and <= 'ۿ') ? unit : null;
        return (FoodBaseUnit.Piece, english, arabic);
    }
}
