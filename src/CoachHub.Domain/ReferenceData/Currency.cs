namespace CoachHub.Domain.ReferenceData;

public sealed class Currency : ActiveReferenceEntity
{
    private Currency() { }

    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Symbol { get; private set; }

    public static Currency Create(string code, string name, string? symbol, bool isActive = true)
    {
        var item = new Currency();
        item.Update(code, name, symbol, isActive);
        return item;
    }

    public void Update(string code, string name, string? symbol, bool isActive)
    {
        code = Required(code, 10, nameof(code)).ToUpperInvariant();
        if (!IsCode(code)) throw new ArgumentException("Use the currency's three-letter code, such as EGP or USD.", nameof(code));
        Code = code;
        Name = Required(name, 100, nameof(name));
        Symbol = Optional(symbol, 10, nameof(symbol));
        SetActive(isActive);
    }

    /// <summary>An ISO 4217 style code: three letters.</summary>
    public static bool IsCode(string code) => code.Trim() is { Length: 3 } value && value.All(char.IsAsciiLetter);
}