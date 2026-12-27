using System.Globalization;
using System.Xml.Linq;
using CoachHub.Application.Media;

namespace CoachHub.IntegrationTests.Security;

/// <summary>The tracked web.config for IIS hosts.</summary>
public sealed class IisSettingsTests
{
    private readonly XDocument _config = XDocument.Load(Path.Combine(RepositoryRoot(), "src/CoachHub.API/web.config"));

    [Fact]
    public void Requests_leave_room_for_the_largest_shared_file_and_its_form()
    {
        var limit = long.Parse(
            Assert.Single(_config.Descendants("requestLimits")).Attribute("maxAllowedContentLength")!.Value, CultureInfo.InvariantCulture);

        Assert.InRange(limit, MediaService.MaximumSharedFileSizeBytes + 1024 * 1024, 60 * 1024 * 1024);
    }

    /// <summary>The file is public. Every setting that may be secret belongs in the host's environment variables.</summary>
    [Fact]
    public void It_sets_nothing_but_the_memory_limit() =>
        Assert.Equal(["DOTNET_GCHeapHardLimit"], _config.Descendants("environmentVariable").Select(x => x.Attribute("name")!.Value));

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "CoachHub.slnx"))) folder = folder.Parent;
        return folder.FullName;
    }
}
