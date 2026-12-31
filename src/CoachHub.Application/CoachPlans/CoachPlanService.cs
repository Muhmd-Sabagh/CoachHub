using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Domain.CoachPlans;

namespace CoachHub.Application.CoachPlans;

/// <summary>
/// What coaches pay the platform for (D8): the plans, each coach's subscription and the payments the administrator
/// records by hand. Separate from what clients pay their coach.
/// </summary>
public sealed class CoachPlanService(ICoachPlanRepository repository, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<PlatformPlanResponse>> ListPlansAsync(CancellationToken cancellationToken)
    {
        var coaches = await repository.CoachesPerPlanAsync(cancellationToken);
        var currencies = await repository.CurrencyCodesAsync(cancellationToken);
        return (await repository.ListPlansAsync(cancellationToken)).Select(plan => Map(plan, coaches, currencies)).ToArray();
    }

    public async Task<PlatformPlanResponse> CreatePlanAsync(PlatformPlanInput input, CancellationToken cancellationToken)
    {
        var terms = await TermsAsync(input.Price, input.CurrencyId, input.BillingMonths, input.MaxActiveClients, input.StorageGigabytes, cancellationToken);
        var plan = DomainValidation.Run(() => PlatformPlan.Create(input.NameEn, input.NameAr, terms, input.IsActive), "plan");
        repository.Add(plan);
        await repository.SaveChangesAsync(cancellationToken);
        return Map(plan, new Dictionary<Guid, int>(), await repository.CurrencyCodesAsync(cancellationToken));
    }

    /// <summary>Changes what is sold from now on; coaches keep the terms they have.</summary>
    public async Task<PlatformPlanResponse> UpdatePlanAsync(Guid id, PlatformPlanInput input, CancellationToken cancellationToken)
    {
        var plan = await repository.FindPlanAsync(id, cancellationToken) ?? throw new NotFoundException("Plan", id);
        var terms = await TermsAsync(input.Price, input.CurrencyId, input.BillingMonths, input.MaxActiveClients, input.StorageGigabytes, cancellationToken);
        DomainValidation.Run(() => plan.Update(input.NameEn, input.NameAr, terms, input.IsActive), "plan");
        await repository.SaveChangesAsync(cancellationToken);
        return Map(plan, await repository.CoachesPerPlanAsync(cancellationToken), await repository.CurrencyCodesAsync(cancellationToken));
    }

    public async Task<CoachPlanResponse> GetAsync(Guid coachId, CancellationToken cancellationToken)
    {
        var standing = await repository.StandingAsync(coachId, cancellationToken) ?? throw new NotFoundException("Coach", coachId);
        var subscription = await repository.FindSubscriptionAsync(coachId, cancellationToken);
        var currencies = await repository.CurrencyCodesAsync(cancellationToken);
        var payments = await repository.ListPaymentsAsync(coachId, cancellationToken);
        return new CoachPlanResponse(
            standing.StatusOn(timeProvider.Today()),
            subscription is null ? null : new CoachSubscriptionResponse(
                subscription.PlanId, subscription.PlanNameEn, subscription.PlanNameAr, subscription.Price, subscription.CurrencyId,
                currencies[subscription.CurrencyId], subscription.BillingMonths, subscription.MaxActiveClients,
                subscription.StorageGigabytes, subscription.IsTrial, subscription.StartsOn, subscription.EndsOn, subscription.ReadOnlyFrom),
            new CoachUsage(
                await repository.CountActiveClientsAsync(coachId, cancellationToken),
                await repository.SumStorageAsync(coachId, cancellationToken)),
            payments.Select(x => new CoachPaymentResponse(x.Id, x.PlanNameEn, x.PlanNameAr, x.Amount, currencies[x.CurrencyId],
                x.PaidOn, x.PeriodStart, x.PeriodEnd, x.Reference, x.RecordedAt, x.VoidedAt, x.VoidReason)).ToArray());
    }

    /// <summary>The signed-in coach's own plan.</summary>
    public Task<CoachPlanResponse> MineAsync(CancellationToken cancellationToken) =>
        GetAsync(currentUser.CoachId ?? throw new ForbiddenException("Only coaches have a plan."), cancellationToken);

    /// <summary>Gives a new coach a plan on its own terms, with an optional trial. The caller saves.</summary>
    public async Task StartAsync(Guid coachId, Guid planId, int trialDays, CancellationToken cancellationToken)
    {
        var plan = await FindSellablePlanAsync(planId, cancellationToken);
        repository.Add(DomainValidation.Run(() => CoachSubscription.Start(coachId, plan, trialDays, timeProvider.Today()), "trialDays"));
    }

    /// <summary>Gives the coach a plan, moves them to another, or changes their price, limits or end date.</summary>
    public async Task<CoachPlanResponse> SetSubscriptionAsync(Guid coachId, CoachSubscriptionInput input, CancellationToken cancellationToken)
    {
        if (!await repository.CoachExistsAsync(coachId, cancellationToken)) throw new NotFoundException("Coach", coachId);
        var subscription = await repository.FindSubscriptionAsync(coachId, cancellationToken);
        // A coach may keep a plan that is no longer sold, but nobody moves to one.
        var plan = subscription?.PlanId == input.PlanId
            ? await repository.FindPlanAsync(input.PlanId, cancellationToken) ?? throw new NotFoundException("Plan", input.PlanId)
            : await FindSellablePlanAsync(input.PlanId, cancellationToken);
        var terms = await TermsAsync(input.Price, input.CurrencyId, input.BillingMonths, input.MaxActiveClients, input.StorageGigabytes, cancellationToken);
        DomainValidation.Run(() =>
        {
            var target = subscription ?? CoachSubscription.Start(coachId, plan, 0, timeProvider.Today());
            target.Change(plan, terms, input.IsTrial, input.EndsOn);
            if (subscription is null) repository.Add(target);
        }, "subscription");
        await repository.SaveChangesAsync(cancellationToken);
        return await GetAsync(coachId, cancellationToken);
    }

    public async Task<CoachPlanResponse> RecordPaymentAsync(Guid coachId, CoachPaymentInput input, CancellationToken cancellationToken)
    {
        var subscription = await FindSubscriptionAsync(coachId, cancellationToken);
        repository.Add(DomainValidation.Run(() =>
            subscription.Pay(input.Amount, input.PaidOn, input.Months, input.Reference, timeProvider.Today(), timeProvider.GetUtcNow()), "payment"));
        await repository.SaveChangesAsync(cancellationToken);
        return await GetAsync(coachId, cancellationToken);
    }

    public async Task<CoachPlanResponse> VoidPaymentAsync(Guid coachId, Guid paymentId, VoidCoachPaymentInput input, CancellationToken cancellationToken)
    {
        var subscription = await FindSubscriptionAsync(coachId, cancellationToken);
        var payment = (await repository.ListPaymentsAsync(coachId, cancellationToken)).SingleOrDefault(x => x.Id == paymentId)
            ?? throw new NotFoundException("Payment", paymentId);
        if (payment.VoidedAt is not null) throw new ConflictException("The payment is already voided.");
        DomainValidation.Run(() => subscription.Void(payment, input.Reason, timeProvider.GetUtcNow()), "reason");
        await repository.SaveChangesAsync(cancellationToken);
        return await GetAsync(coachId, cancellationToken);
    }

    private async Task<CoachSubscription> FindSubscriptionAsync(Guid coachId, CancellationToken cancellationToken)
    {
        if (!await repository.CoachExistsAsync(coachId, cancellationToken)) throw new NotFoundException("Coach", coachId);
        return await repository.FindSubscriptionAsync(coachId, cancellationToken)
            ?? throw new ConflictException("Give the coach a plan first.");
    }

    private async Task<PlatformPlan> FindSellablePlanAsync(Guid planId, CancellationToken cancellationToken) =>
        await repository.FindPlanAsync(planId, cancellationToken) is { IsActive: true } plan
            ? plan
            : throw Validation("planId", "Choose an active plan.");

    private async Task<PlanTerms> TermsAsync(decimal price, Guid currencyId, int months, int? clients, decimal? storage, CancellationToken cancellationToken) =>
        (await repository.CurrencyCodesAsync(cancellationToken)).ContainsKey(currencyId)
            ? new PlanTerms(price, currencyId, months, clients, storage)
            : throw Validation("currencyId", "Choose a currency.");

    private static PlatformPlanResponse Map(PlatformPlan plan, IReadOnlyDictionary<Guid, int> coaches, IReadOnlyDictionary<Guid, string> currencies) =>
        new(plan.Id, plan.NameEn, plan.NameAr, plan.Price, plan.CurrencyId, currencies[plan.CurrencyId], plan.BillingMonths,
            plan.MaxActiveClients, plan.StorageGigabytes, plan.IsActive, coaches.GetValueOrDefault(plan.Id));

    private static ValidationException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}
