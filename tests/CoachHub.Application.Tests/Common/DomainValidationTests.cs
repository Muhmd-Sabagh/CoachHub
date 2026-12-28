using CoachHub.Application.Common.Exceptions;

namespace CoachHub.Application.Tests.Common;

public sealed class DomainValidationTests
{
    [Fact]
    public void Messages_leave_out_what_the_framework_adds()
    {
        Assert.Equal("Enter a weight.", DomainValidation.MessageOf(new ArgumentException("Enter a weight.", "weightKg")));
        Assert.Equal("Too low.", DomainValidation.MessageOf(new ArgumentOutOfRangeException("calories", -5, "Too low.")));
        Assert.Equal("The value is out of range.", DomainValidation.MessageOf(new ArgumentOutOfRangeException("order")));
        Assert.Equal("No parameter.", DomainValidation.MessageOf(new ArgumentException("No parameter.")));
    }
}
