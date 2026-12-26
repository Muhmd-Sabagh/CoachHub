using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Domain.Common;
using CoachHub.Domain.ReferenceData;

namespace CoachHub.Application.ReferenceData;

public sealed class PackageService(IReferenceRepository<Package> repository, IReferenceRepository<Currency> currencies, CoachOwnership ownership)
    : ReferenceDataService<Package, PackageInput, PackageResponse>(repository)
{
    protected override string ResourceName => "Package";

    protected override void Validate(PackageInput input)
    {
        var errors = new Dictionary<string, string[]>();
        Required(errors, "nameEn", input.NameEn, 100);
        Optional(errors, "nameAr", input.NameAr, 100);
        Optional(errors, "description", input.Description, 500);
        if (input.DefaultPrice is < 0.01m or > Money.Maximum)
            errors["defaultPrice"] = ["Price must be between 0.01 and 1000000."];
        else if (input.DefaultPrice is { } price && !Money.HasCents(price))
            errors["defaultPrice"] = ["Enter an amount with at most 2 decimals."];
        if (input.DefaultPrice.HasValue && input.DefaultCurrencyId is null)
            errors["defaultCurrencyId"] = ["Choose the currency of the price."];
        if (input.DefaultCurrencyId.HasValue && input.DefaultPrice is null)
            errors["defaultPrice"] = ["Enter the price, or leave the currency empty."];
        if (input.DefaultDurationMonths is < 1 or > Package.MaximumDefaultMonths)
            errors["defaultDurationMonths"] = [$"Must be between 1 and {Package.MaximumDefaultMonths}."];
        ThrowValidation(errors);
    }

    protected override async Task CheckReferencesAsync(PackageInput input, CancellationToken cancellationToken)
    {
        if (input.DefaultCurrencyId is { } currencyId && await currencies.FindAsync(currencyId, cancellationToken) is null)
            throw new ValidationException(new Dictionary<string, string[]> { ["defaultCurrencyId"] = ["The selected currency does not exist."] });
    }

    protected override string UniquenessKey(PackageInput input) => input.NameEn;
    protected override async Task<Guid?> ResolveOwnerAsync(PackageInput input, CancellationToken cancellationToken) =>
        await ownership.ForNewRecordAsync(input.CoachId, cancellationToken);
    protected override Guid? OwnerOf(Package entity) => entity.CoachId;
    protected override Package Create(PackageInput input, Guid? ownerCoachId)
    {
        var package = Package.Create(ownerCoachId!.Value, input.NameEn, input.NameAr, input.Description, input.IsActive);
        package.SetSaleDefaults(input.DefaultPrice, input.DefaultCurrencyId, input.DefaultDurationMonths);
        return package;
    }

    protected override void Update(Package entity, PackageInput input)
    {
        entity.Update(input.NameEn, input.NameAr, input.Description, input.IsActive);
        entity.SetSaleDefaults(input.DefaultPrice, input.DefaultCurrencyId, input.DefaultDurationMonths);
    }

    protected override PackageResponse Map(Package entity) =>
        new(entity.Id, entity.CoachId, entity.NameEn, entity.NameAr, entity.Description, entity.IsActive,
            entity.DefaultPrice, entity.DefaultCurrencyId, entity.DefaultCurrency?.Code, entity.DefaultDurationMonths);
}