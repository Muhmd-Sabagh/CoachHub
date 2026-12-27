using CoachHub.Infrastructure.Media;

namespace CoachHub.IntegrationTests.Media;

public sealed class SpooledContentTests
{
    [Theory]
    [InlineData(100, 100L, typeof(MemoryStream))]
    [InlineData(SpooledContent.MemoryLimit + 1, SpooledContent.MemoryLimit + 1L, typeof(FileStream))]
    [InlineData(100, null, typeof(FileStream))]
    public async Task Large_or_unmeasured_files_stay_out_of_memory_and_can_be_read_in_any_order(int size, long? length, Type expected)
    {
        var bytes = new byte[size];
        Random.Shared.NextBytes(bytes);

        var copy = await SpooledContent.CopyAsync(new MemoryStream(bytes), length, CancellationToken.None);
        Assert.IsType(expected, copy);
        Assert.Equal((0L, (long)size, true), (copy.Position, copy.Length, copy.CanSeek));

        copy.Position = size - 1;
        Assert.Equal(bytes[^1], copy.ReadByte());

        var file = (copy as FileStream)?.Name;
        await copy.DisposeAsync();
        Assert.False(file is not null && File.Exists(file));
    }
}
