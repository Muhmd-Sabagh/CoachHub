using CoachHub.Domain.GroupMessages;

namespace CoachHub.Domain.Tests.GroupMessages;

public sealed class GroupMessageTests
{
    private static readonly Guid Coach = Guid.NewGuid();
    private static readonly Guid Client = Guid.NewGuid();

    private static GroupMessage Create(string? text, params Guid[] clients) => GroupMessage.Create(Coach, text, clients, DateTimeOffset.UtcNow);

    [Fact]
    public void It_goes_to_each_client_once()
    {
        var message = Create("  Holiday on Friday ", Client, Guid.NewGuid(), Client);
        Assert.Equal("Holiday on Friday", message.Text);
        Assert.Equal(2, message.Recipients.Count);
        Assert.All(message.Recipients, x => Assert.Equal((Coach, message.Id, GroupMessageStatus.Pending), (x.CoachId, x.GroupMessageId, x.Status)));
    }

    [Fact]
    public void It_needs_a_text_and_clients_within_the_limits()
    {
        Assert.Throws<ArgumentException>(() => Create("  ", Client));
        Assert.Throws<ArgumentException>(() => Create(new string('x', GroupMessage.MaximumTextLength + 1), Client));
        Assert.Throws<ArgumentException>(() => Create("Hi"));
        Assert.Throws<ArgumentException>(() => Create("Hi", Guid.Empty));
        Assert.Throws<ArgumentException>(() => Create("Hi", [.. Enumerable.Range(0, GroupMessage.MaximumRecipients + 1).Select(_ => Guid.NewGuid())]));
    }

    [Fact]
    public void The_name_goes_where_the_coach_put_it() =>
        Assert.Equal("Hi Mona, see you, Mona", GroupMessage.TextFor("Hi {name}, see you, {Name}", "Mona"));

    [Fact]
    public void A_client_is_handled_once()
    {
        var recipient = Create("Hi", Client).Recipients.Single();
        Assert.Throws<InvalidOperationException>(() => recipient.LinkTo(Guid.NewGuid()));
        recipient.MarkSent();
        recipient.LinkTo(Client);
        Assert.Equal((GroupMessageStatus.Sent, Client), (recipient.Status, recipient.ChatMessageId!.Value));
        Assert.Throws<InvalidOperationException>(recipient.MarkNotSent);
    }
}
