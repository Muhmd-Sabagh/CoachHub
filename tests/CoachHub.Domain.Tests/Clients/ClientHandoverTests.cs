using CoachHub.Domain.Clients;

namespace CoachHub.Domain.Tests.Clients;

public sealed class ClientHandoverTests
{
    private static readonly Guid From = Guid.NewGuid();
    private static readonly Guid To = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 9, 0, 0, TimeSpan.Zero);

    private static ClientHandover Offer(string? message = null, Guid? to = null) =>
        ClientHandover.Offer(Client.Create(From, "Mona", null, null, new DateOnly(2026, 1, 1)), "Sara", to ?? To, "Karim", message, Now);

    [Fact]
    public void The_client_answers_first_and_the_new_coach_completes_it()
    {
        var offer = Offer("  Wants powerlifting ");
        Assert.Equal((From, To, "Mona", "Wants powerlifting", HandoverStatus.AwaitingClient),
            (offer.CoachId, offer.ToCoachId, offer.ClientName, offer.Message, offer.StatusOn(Now)));
        Assert.Throws<InvalidOperationException>(() => offer.AnswerAsCoach(true, Now));
        offer.AnswerAsClient(true, Now);
        Assert.Throws<InvalidOperationException>(() => offer.AnswerAsClient(false, Now));
        offer.AnswerAsCoach(true, Now.AddDays(1));
        Assert.Equal((HandoverStatus.Completed, Now.AddDays(1)), (offer.StatusOn(Now.AddDays(30)), offer.ClosedAt));
        Assert.Throws<InvalidOperationException>(() => offer.Cancel(Now));
    }

    [Fact]
    public void Either_side_can_decline_and_the_offering_coach_can_cancel_until_it_is_closed()
    {
        var byClient = Offer();
        byClient.AnswerAsClient(false, Now);
        var byCoach = Offer();
        byCoach.AnswerAsClient(true, Now);
        byCoach.AnswerAsCoach(false, Now);
        var cancelled = Offer();
        cancelled.AnswerAsClient(true, Now);
        cancelled.Cancel(Now);
        Assert.Equal([HandoverStatus.DeclinedByClient, HandoverStatus.DeclinedByCoach, HandoverStatus.Cancelled],
            new[] { byClient, byCoach, cancelled }.Select(x => x.Status));
        Assert.All([byClient, byCoach, cancelled], x => Assert.False(x.IsOpen(Now)));
    }

    [Fact]
    public void An_offer_lapses_after_its_days()
    {
        var offer = Offer();
        var end = Now.AddDays(ClientHandover.ValidDays);
        offer.CloseExpired(end.AddSeconds(-1));
        Assert.True(offer.IsOpen(end.AddSeconds(-1)));
        Assert.Equal((HandoverStatus.Expired, false), (offer.StatusOn(end), offer.IsOpen(end)));
        Assert.Throws<InvalidOperationException>(() => offer.AnswerAsClient(true, end));
        offer.CloseExpired(end);
        Assert.Equal((HandoverStatus.Expired, end), (offer.Status, offer.ClosedAt));
    }

    [Fact]
    public void It_needs_another_coach_and_a_short_message()
    {
        Assert.Equal("toCoachId", Assert.Throws<ArgumentException>(() => Offer(to: From)).ParamName);
        Assert.Equal("message", Assert.Throws<ArgumentException>(() => Offer(new string('a', ClientHandover.MaximumMessageLength + 1))).ParamName);
    }
}
