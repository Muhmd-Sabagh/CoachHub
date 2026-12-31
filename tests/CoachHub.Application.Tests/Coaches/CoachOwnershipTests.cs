using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Tenancy;

namespace CoachHub.Application.Tests.Coaches;

public sealed class CoachOwnershipTests
{
    [Fact]
    public void A_coach_always_owns_what_they_create()
    {
        var coachId = Guid.NewGuid();
        var ownership = new CoachOwnership(FakeCurrentUser.ForCoach(coachId));

        Assert.Equal(coachId, ownership.ForNewRecord());
        Assert.Equal(coachId, ownership.ForNewCatalogEntry());
    }

    [Fact]
    public void An_administrator_creates_platform_catalog_entries_and_no_coach_records()
    {
        var ownership = new CoachOwnership(FakeCurrentUser.Administrator());

        Assert.Null(ownership.ForNewCatalogEntry());
        Assert.Throws<ForbiddenException>(() => ownership.ForNewRecord());
    }

    [Theory]
    [InlineData(TenantScope.None)]
    [InlineData(TenantScope.Client)]
    [InlineData(TenantScope.Unrestricted)]
    public void Nobody_else_creates_coach_records(TenantScope scope)
    {
        var ownership = new CoachOwnership(new FakeCurrentUser(scope, Guid.NewGuid(), Guid.NewGuid()));

        Assert.Throws<ForbiddenException>(() => ownership.ForNewRecord());
        Assert.Throws<ForbiddenException>(() => ownership.ForNewCatalogEntry());
    }
}
