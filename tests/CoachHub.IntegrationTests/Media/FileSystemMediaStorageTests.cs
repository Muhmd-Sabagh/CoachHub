using CoachHub.Application.Media;
using CoachHub.Infrastructure.Media;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CoachHub.IntegrationTests.Media;

public sealed class FileSystemMediaStorageTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(
        Path.GetTempPath(),
        "coachhub-media-tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Store_open_and_delete_round_trip_content()
    {
        var storage = new FileSystemMediaStorage(Folder());
        await using var input = new MemoryStream([10, 20, 30]);

        var stored = await storage.StoreAsync(
            input,
            "untrusted.exe",
            "image/png",
            CancellationToken.None);

        Assert.EndsWith(".png", stored.StorageKey);
        Assert.DoesNotContain("untrusted", stored.StorageKey);

        byte[] actual;
        await using (var output = await storage.OpenReadAsync(
            stored.StorageKey,
            CancellationToken.None))
        {
            using var copy = new MemoryStream();
            await output.CopyToAsync(copy);
            actual = copy.ToArray();
        }

        Assert.Equal([10, 20, 30], actual);
        await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
        await Assert.ThrowsAsync<StoredFileMissingException>(() =>
            storage.OpenReadAsync(stored.StorageKey, CancellationToken.None));
    }

    [Fact]
    public async Task A_write_that_fails_halfway_keeps_nothing_and_says_whether_the_disk_is_full()
    {
        var folder = Folder();
        folder.Prepare();
        var storage = new FileSystemMediaStorage(folder);

        // Windows: disk full, quota exceeded. Linux: disk full, quota exceeded.
        foreach (var code in new[] { unchecked((int)0x80070070), unchecked((int)0x8007050F), 28, 122 })
            Assert.True((await FailAsync(new IOException("Full", code))).StorageFull);
        Assert.False((await FailAsync(new IOException("The network name is gone", unchecked((int)0x80070040)))).StorageFull);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            storage.StoreAsync(new FailingStream(new OperationCanceledException()), "a.png", "image/png", CancellationToken.None));

        Assert.Empty(Directory.EnumerateFiles(_storageRoot, "*", SearchOption.AllDirectories));

        Task<FileNotSavedException> FailAsync(Exception error) => Assert.ThrowsAsync<FileNotSavedException>(() =>
            storage.StoreAsync(new FailingStream(error), "a.png", "image/png", CancellationToken.None));
    }

    [Theory]
    [InlineData("media", false)]
    [InlineData(".", false)]
    [InlineData("webapp/media", false)]
    [InlineData("../private/media", true)]
    [InlineData("../site-files", true)]
    [InlineData("..files", false)]
    public void A_deployed_app_refuses_a_folder_that_a_deployment_empties(string configured, bool accepted)
    {
        var site = Path.Combine(_storageRoot, "site");
        Directory.CreateDirectory(site);
        var folder = Folder(configured, "Production", site);

        Assert.Equal(Path.GetFullPath(Path.Combine(site, configured)), folder.Root);
        if (accepted)
        {
            folder.Prepare();
            Assert.True(Directory.Exists(folder.TempRoot));
            Assert.Empty(Directory.EnumerateFiles(folder.Root, "*", SearchOption.AllDirectories));
        }
        else
        {
            Assert.Contains("Media:StorageRoot", Assert.Throws<InvalidOperationException>(folder.Prepare).Message);
            // On a developer machine the folder may be inside the project.
            Folder(configured, "Development", site).Prepare();
        }
    }

    [Fact]
    public void A_folder_that_cannot_be_written_to_stops_startup()
    {
        Directory.CreateDirectory(_storageRoot);
        var file = Path.Combine(_storageRoot, "not-a-folder");
        File.WriteAllText(file, "");

        Assert.Contains("cannot write", Assert.Throws<InvalidOperationException>(Folder(Path.Combine(file, "media")).Prepare).Message);
        Assert.Throws<InvalidOperationException>(() => Folder(" "));
    }

    [Fact]
    public void Startup_removes_what_a_crash_left_but_not_a_running_upload()
    {
        var folder = Folder();
        folder.Prepare();
        var (old, recent) = (Path.Combine(folder.TempRoot, "old.tmp"), Path.Combine(folder.TempRoot, "recent.tmp"));
        File.WriteAllText(old, "");
        File.WriteAllText(recent, "");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        folder.Prepare();

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public void Space_runs_low_near_the_size_of_the_plan(int capacityGigabytes, bool low)
    {
        var folder = Folder();
        folder.Prepare();
        // Only its length is written, not 950 MB of content.
        using (var file = File.Create(Path.Combine(folder.Root, "large.mp4")))
            file.SetLength(950L * 1024 * 1024);
        var space = new MediaSpace(folder, Options.Create(new MediaStorageOptions { CapacityGigabytes = capacityGigabytes }),
            TimeProvider.System, NullLogger<MediaSpace>.Instance);

        Assert.Equal(low, space.Check());
        Assert.Equal(low, space.IsLow);
    }

    private MediaFolder Folder() => Folder(_storageRoot);

    private static MediaFolder Folder(string storageRoot, string environment = "Testing", string? contentRoot = null) => new(
        Options.Create(new MediaStorageOptions { Provider = "FileSystem", StorageRoot = storageRoot }),
        new HostingEnvironment { EnvironmentName = environment, ContentRootPath = contentRoot ?? Path.GetTempPath() },
        NullLogger<MediaFolder>.Instance);

    /// <summary>Some bytes, then the error.</summary>
    private sealed class FailingStream(Exception error) : MemoryStream(new byte[100_000])
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[100_000], cancellationToken);
            await destination.FlushAsync(cancellationToken);
            throw error;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}