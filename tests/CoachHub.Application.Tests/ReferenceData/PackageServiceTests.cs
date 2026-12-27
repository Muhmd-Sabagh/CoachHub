using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.ReferenceData;

namespace CoachHub.Application.Tests.ReferenceData;

public sealed class PackageServiceTests
{
    [Fact]
    public async Task Create_accepts_optional_arabic_name_and_maps_response()
    {
        var repository = new FakeRepository();
        var service = new PackageService(repository, new FakeCurrencies(), TestTenancy.CoachOwnership());

        var response = await service.CreateAsync(
            new PackageInput("Premium", null, "Coaching", true),
            CancellationToken.None);

        Assert.Equal("Premium", response.NameEn);
        Assert.Null(response.NameAr);
        Assert.Equal(TestTenancy.CoachId, response.CoachId);
        Assert.NotNull(repository.Added);
    }

    [Fact]
    public async Task Create_rejects_missing_english_name()
    {
        var repository = new FakeRepository();
        var service = new PackageService(repository, new FakeCurrencies(), TestTenancy.CoachOwnership());

        var exception = await Assert.ThrowsAsync<ValidationException>(() =>
            service.CreateAsync(
                new PackageInput(" ", "العربية", null, true),
                CancellationToken.None));

        Assert.Contains("nameEn", exception.Errors);
        Assert.Null(repository.Added);
    }

    [Fact]
    public async Task Duplicate_english_name_is_a_conflict()
    {
        var repository = new FakeRepository { KeyExists = true };
        var service = new PackageService(repository, new FakeCurrencies(), TestTenancy.CoachOwnership());

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.CreateAsync(
                new PackageInput("Premium", null, null, true),
                CancellationToken.None));
    }

    [Theory]
    [InlineData(0.0, true, 1, "defaultPrice")]
    [InlineData(10.999, true, 1, "defaultPrice")]
    [InlineData(10.0, false, 1, "defaultCurrencyId")]
    [InlineData(null, true, 1, "defaultPrice")]
    [InlineData(10.0, true, 0, "defaultDurationMonths")]
    [InlineData(10.0, true, 37, "defaultDurationMonths")]
    public async Task Sale_defaults_are_checked(double? price, bool withCurrency, int months, string field)
    {
        var repository = new FakeRepository();
        var service = new PackageService(repository, new FakeCurrencies(), TestTenancy.CoachOwnership());

        var exception = await Assert.ThrowsAsync<ValidationException>(() => service.CreateAsync(
            new PackageInput("Premium", null, null, DefaultPrice: (decimal?)price, DefaultCurrencyId: withCurrency ? Guid.NewGuid() : null, DefaultDurationMonths: months),
            CancellationToken.None));

        Assert.Equal([field], exception.Errors.Keys);
        Assert.Null(repository.Added);
    }

    /// <summary>Knows every currency.</summary>
    private sealed class FakeCurrencies : IReferenceRepository<Currency>
    {
        public Task<Currency?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<Currency?>(Currency.Create("EGP", "Egyptian pound", null));
        public Task<PagedResult<Currency>> ListAsync(ReferenceListQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> KeyExistsAsync(string key, Guid? excludingId, Guid? coachId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task AddAsync(Currency entity, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SaveChangesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(Currency entity, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeRepository : IReferenceRepository<Package>
    {
        public Package? Added { get; private set; }
        public bool KeyExists { get; init; }

        public Task<PagedResult<Package>> ListAsync(ReferenceListQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<Package>([], query.PageNumber, query.PageSize, 0));
        public Task<Package?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<Package?>(null);
        public Task<bool> KeyExistsAsync(string key, Guid? excludingId, Guid? coachId, CancellationToken cancellationToken) =>
            Task.FromResult(KeyExists);
        public Task AddAsync(Package entity, CancellationToken cancellationToken)
        {
            Added = entity;
            return Task.CompletedTask;
        }
        public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DeleteAsync(Package entity, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}