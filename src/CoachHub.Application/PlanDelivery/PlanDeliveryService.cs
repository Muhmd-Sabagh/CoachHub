using CoachHub.Application.Clients;
using CoachHub.Application.Coaches;
using CoachHub.Application.Common;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Localization;
using CoachHub.Application.Communications;
using CoachHub.Application.Notifications;
using CoachHub.Domain.Communications;
using CoachHub.Domain.PlanDelivery;

namespace CoachHub.Application.PlanDelivery;

public sealed class PlanDeliveryService(IPlanDeliveryRepository repository, IClientRepository clients, NotificationService notifications,
    IAppLinks links, ITransactionRunner transactions, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<DeliveredPlanResponse>> ListAsync(Guid clientId, CancellationToken token) => (await repository.ListAsync(clientId, token)).Select(Map).ToArray();
    public async Task<DeliveredPlanResponse> DeliverAsync(DeliveredPlanInput input, CancellationToken token)
    {
        if (input.Language?.Trim().ToLowerInvariant() is not ("en" or "ar"))
            throw Validation("language", "Language must be en or ar.");
        if (input.PlanType == DeliveredPlanType.Diet && input.VariantId is null)
            throw Validation("variantId", "Choose the diet variant to deliver.");
        if (input.PlanType == DeliveredPlanType.Workout && input.VariantId is not null)
            throw Validation("variantId", "Workout plans have no variants.");
        var client = await clients.FindAsync(input.ClientId, token) ?? throw new NotFoundException("Client", input.ClientId);
        var snapshot = await repository.SnapshotAsync(input.PlanType, input.PlanId, input.VersionNumber, input.VariantId, input.Language, token)
            ?? throw new NotFoundException("Plan version", input.VersionNumber is { } number ? $"{input.PlanId} v{number}" : input.PlanId);
        CoachOwnership.EnsureSameCoach(client.CoachId, snapshot.CoachId, "planId", "The plan belongs to another coach.");
        if (input.Channel is DeliveryChannel.Email or DeliveryChannel.WhatsApp && string.IsNullOrWhiteSpace(input.Recipient))
            throw Validation("recipient", "A recipient is required.");
        DeliveredPlan? delivery = null;
        // Together, so a refused delivery never leaves a message behind that announces it.
        await transactions.RunAsync(async cancellation =>
        {
            Guid? notificationId = null;
            if (input.Channel is DeliveryChannel.Email or DeliveryChannel.WhatsApp)
            {
                var channel = input.Channel == DeliveryChannel.Email ? NotificationChannel.Email : NotificationChannel.WhatsApp;
                var (title, body) = Announcement(input.PlanType, snapshot.Name, input.Language.Trim().ToLowerInvariant());
                notificationId = (await notifications.ScheduleAsync(new(input.ClientId, channel, input.Recipient!, title, body, null), cancellation)).Id;
            }
            try
            {
                delivery = DeliveredPlan.Create(client.CoachId, input.ClientId, input.PlanType, input.PlanId,
                    snapshot.RevisionId, snapshot.VersionNumber, input.VariantId,
                    snapshot.Name, input.Language, snapshot.SnapshotJson, input.Channel, notificationId, timeProvider.GetUtcNow());
            }
            catch (ArgumentException exception) { throw Validation("delivery", DomainValidation.MessageOf(exception)); }
            await repository.AddAsync(delivery, cancellation);
        }, token);
        return Map(delivery!);
    }

    /// <summary>
    /// The message is in the language of the plan that is sent, not of the coach who sends it. It links to the client's
    /// own plan screen and never carries the plan itself, which would leave health data in mailboxes.
    /// </summary>
    private (string Title, string Body) Announcement(DeliveredPlanType type, string plan, string language)
    {
        var (code, path) = type == DeliveredPlanType.Diet ? ("notice.dietDelivery", "/app/nutrition") : ("notice.workoutDelivery", "/app/training");
        var body = Messages.Text(code + ".body", language, plan);
        return (Messages.Text(code + ".title", language),
            links.Absolute(path) is { } link ? $"{body}\n\n{Messages.Text("notice.planLink", language, link)}" : body);
    }

    private static DeliveredPlanResponse Map(DeliveredPlan x) => new(x.Id, x.ClientId, x.PlanType, x.PlanId, x.RevisionId, x.RevisionNumber, x.VariantId,
        x.PlanNameSnapshot, x.Language, x.Channel, x.NotificationId, x.DeliveredAt);
    private static ValidationException Validation(string key, string message) => new(new Dictionary<string, string[]> { [key] = [message] });
}
