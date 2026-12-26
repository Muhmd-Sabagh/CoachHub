using CoachHub.Domain.Common;

namespace CoachHub.Domain.ReferenceData;

public sealed class Package : ActiveReferenceEntity, IBilingualReference, ITenantOwned
{
    public const int MaximumDefaultMonths = 36;

    private Package() { }

    public Guid CoachId { get; private set; }

    public string NameEn { get; private set; } = string.Empty;
    public string? NameAr { get; private set; }
    public string? Description { get; private set; }

    /// <summary>What a new sale or renewal of this package starts from (P24). The sale keeps its own copy.</summary>
    public decimal? DefaultPrice { get; private set; }
    public Guid? DefaultCurrencyId { get; private set; }
    public Currency? DefaultCurrency { get; private set; }
    public int? DefaultDurationMonths { get; private set; }

    public static Package Create(Guid coachId, string nameEn, string? nameAr, string? description, bool isActive = true)
    {
        var item = new Package { CoachId = TenantKey.Required(coachId) };
        item.Update(nameEn, nameAr, description, isActive);
        return item;
    }

    public void Update(string nameEn, string? nameAr, string? description, bool isActive)
    {
        NameEn = Required(nameEn, 100, nameof(nameEn));
        NameAr = Optional(nameAr, 100, nameof(nameAr));
        Description = Optional(description, 500, nameof(description));
        SetActive(isActive);
    }

    /// <summary>All optional; a price needs its currency, and the other way round.</summary>
    public void SetSaleDefaults(decimal? price, Guid? currencyId, int? durationMonths)
    {
        if (price.HasValue != currencyId.HasValue || currencyId == Guid.Empty)
            throw new ArgumentException("A default price and its currency go together.", nameof(price));
        if (durationMonths is < 1 or > MaximumDefaultMonths)
            throw new ArgumentOutOfRangeException(nameof(durationMonths), "The default duration must be between 1 and 36 months.");
        DefaultPrice = price is { } amount ? Money.Required(amount, nameof(price)) : null;
        DefaultCurrencyId = currencyId;
        DefaultDurationMonths = durationMonths;
    }
}