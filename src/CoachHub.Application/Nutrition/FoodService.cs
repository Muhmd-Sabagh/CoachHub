using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Application.Media;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.Nutrition;
using CoachHub.Domain.ReferenceData;

namespace CoachHub.Application.Nutrition;

/// <summary>
/// The food catalog (§5): platform foods managed by administrators, plus each coach's custom foods.
/// Searches cover both; the query filter hides other coaches' custom foods. A coach also changes or hides a default
/// food for their own workspace (P28); every read answers the coach's version to the coach and their clients.
/// </summary>
public sealed class FoodService(
    IFoodRepository repository,
    IReferenceRepository<FoodCategory> categories,
    IMediaRepository mediaRepository,
    CoachOwnership ownership,
    ICurrentUser currentUser)
{
    public async Task<PagedResult<FoodResponse>> ListAsync(
        FoodQuery query,
        CancellationToken cancellationToken)
    {
        var page = await repository.ListAsync(query.Normalize(), cancellationToken);
        return new PagedResult<FoodResponse>(
            page.Items.Select(Map).ToArray(),
            page.PageNumber,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<FoodResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Map(await repository.FindSeenAsync(id, cancellationToken) ?? throw new NotFoundException("Food item", id));

    public async Task<FoodResponse> CreateAsync(FoodInput input, CancellationToken cancellationToken)
    {
        var owner = ownership.ForNewCatalogEntry();
        await ValidateReferencesAsync(input, owner, cancellationToken);
        var food = DomainValidation.Run(() => FoodItem.Create(owner, Values(input), UnitValues(input)), "food");
        await repository.AddAsync(food, cancellationToken);
        return Map(food);
    }

    public async Task<FoodResponse> UpdateAsync(
        Guid id,
        FoodInput input,
        CancellationToken cancellationToken)
    {
        var food = await FindRequiredAsync(id, cancellationToken);
        if (food.IsPlatform && !currentUser.IsAdministrator) return await ChangeDefaultAsync(food, input, cancellationToken);
        await ValidateReferencesAsync(input, food.CoachId, cancellationToken);
        // A coach's calories are per 100 of the unit they were entered for.
        if (food.IsPlatform && food.BaseUnit != input.BaseUnit && await repository.IsChangedByACoachAsync(id, cancellationToken))
            throw new ConflictException("Coaches changed this food, so what it is measured in can't change. Create a new food instead.");
        DomainValidation.Run(() => food.Update(Values(input), UnitValues(input)), "food");
        await repository.SaveChangesAsync(cancellationToken);
        return Map(food);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var food = await FindWritableAsync(id, cancellationToken);
        await repository.DeleteAsync(food, cancellationToken);
    }

    /// <summary>Goes back to the default food: the coach's changes and units are removed (P28).</summary>
    public async Task<FoodResponse> ResetAsync(Guid id, CancellationToken cancellationToken)
    {
        var food = await FindRequiredAsync(id, cancellationToken);
        var coachId = ownership.ForNewRecord();
        if (await repository.FindChangeAsync(id, cancellationToken) is { } change)
        {
            food.RemoveUnitsOf(coachId);
            await repository.SaveChangeAsync(change, null, cancellationToken);
        }
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Stores what the coach's version of a default food changes; the default stays as it is.</summary>
    private async Task<FoodResponse> ChangeDefaultAsync(FoodItem food, FoodInput input, CancellationToken cancellationToken)
    {
        var coachId = ownership.ForNewRecord();
        await ValidateReferencesAsync(input, coachId, cancellationToken);
        var existing = await repository.FindChangeAsync(food.Id, cancellationToken);
        FoodItemChange? wanted = null;
        DomainValidation.Run(() => { wanted = food.ChangeFor(coachId, existing, Values(input), UnitValues(input)); }, "food");
        await repository.SaveChangeAsync(existing, wanted, cancellationToken);
        return await GetAsync(food.Id, cancellationToken);
    }

    internal static FoodValues Values(FoodInput input) => new(
        input.NameEn,
        input.NameAr,
        input.FoodCategoryId,
        input.BaseUnit,
        input.ServingSize ?? DefaultServing(input.BaseUnit),
        input.CaloriesPer100,
        input.ProteinPer100,
        input.CarbohydratesPer100,
        input.FatPer100,
        input.FiberPer100,
        input.SugarPer100,
        input.SodiumMgPer100,
        input.PieceNameEn,
        input.PieceNameAr,
        input.MediaId,
        input.IsActive);

    /// <summary>One piece, or 100 g / 100 ml, when no serving size is given.</summary>
    internal static decimal DefaultServing(FoodBaseUnit unit) => unit == FoodBaseUnit.Piece ? 1m : 100m;

    private static IReadOnlyCollection<FoodUnitValues> UnitValues(FoodInput input) =>
        (input.Units ?? []).Select(unit => new FoodUnitValues(unit.Id, unit.NameEn, unit.NameAr, unit.BaseQuantity)).ToArray();

    internal static FoodResponse Map(FoodItem food) => new(
        food.Id,
        food.CoachId,
        !food.IsPlatform,
        food.NameEn,
        food.NameAr,
        food.FoodCategoryId,
        food.BaseUnit,
        food.BaseUnitLabel,
        food.PieceNameEn,
        food.PieceNameAr,
        food.ServingSize,
        food.CaloriesPer100,
        food.ProteinPer100,
        food.CarbohydratesPer100,
        food.FatPer100,
        food.FiberPer100,
        food.SugarPer100,
        food.SodiumMgPer100,
        food.Units.OrderBy(unit => unit.Order)
            .Select(unit => new FoodUnitResponse(unit.Id, unit.NameEn, unit.NameAr, unit.BaseQuantity, unit.CoachId is null)).ToArray(),
        food.MediaId,
        food.IsActive,
        food.IsChanged);

    private async Task ValidateReferencesAsync(FoodInput input, Guid? owner, CancellationToken cancellationToken)
    {
        if (input.FoodCategoryId == Guid.Empty || await categories.FindAsync(input.FoodCategoryId, cancellationToken) is null)
            throw Validation("foodCategoryId", "The selected food category does not exist.");

        if (input.MediaId.HasValue)
        {
            var media = await mediaRepository.FindAsync(input.MediaId.Value, cancellationToken);
            // Platform foods show platform images only; a custom food may also use its coach's library.
            var allowed = MediaService.IsPlatformImage(media) ||
                (owner is { } coachId && MediaService.IsCoachLibraryImage(media, coachId));
            if (!allowed)
                throw Validation("mediaId", owner is null
                    ? "The selected media must be an existing platform image."
                    : "The selected media must be a platform image or an image in the coach's library.");
        }
    }

    /// <summary>A visible food the caller may change: administrators the platform's, a coach only their own.</summary>
    private async Task<FoodItem> FindWritableAsync(Guid id, CancellationToken cancellationToken)
    {
        var food = await FindRequiredAsync(id, cancellationToken);
        if (!currentUser.IsAdministrator && food.CoachId != currentUser.CoachId)
            throw new ForbiddenException("Default foods can be changed or hidden, not deleted.");
        return food;
    }

    private async Task<FoodItem> FindRequiredAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.FindAsync(id, cancellationToken)
        ?? throw new NotFoundException("Food item", id);

    private static ValidationException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}
