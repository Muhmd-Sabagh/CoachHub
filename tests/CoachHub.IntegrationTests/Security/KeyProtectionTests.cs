using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CoachHub.Domain.Auditing;
using CoachHub.Infrastructure.Persistence;
using CoachHub.Infrastructure.Security;
using CoachHub.IntegrationTests.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoachHub.IntegrationTests.Security;

/// <summary>Invitation and reset links must survive a redeploy, so their keys live in the database.</summary>
public sealed class KeyProtectionTests : IAsyncLifetime
{
    private readonly SqlServerTestDatabase _database = new();
    private readonly string _certificatePath = Path.Combine(Path.GetTempPath(), $"coachhub-{Guid.NewGuid():N}.pfx");

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync()
    {
        File.Delete(_certificatePath);
        return _database.DisposeAsync();
    }

    [Fact]
    public async Task A_new_host_reads_what_the_previous_one_protected_and_the_key_is_not_audited()
    {
        string link;
        await using (var before = Host()) link = Protector(before).Protect("invitation");

        await using var after = Host();
        Assert.Equal("invitation", Protector(after).Unprotect(link));

        await using var db = _database.CreateContext();
        Assert.NotEmpty(await db.Set<DataProtectionKey>().ToArrayAsync());
        Assert.Empty(await db.Set<AuditEntry>().Where(x => x.EntityType == nameof(DataProtectionKey)).ToArrayAsync());
    }

    [Fact]
    public async Task With_a_certificate_the_stored_key_is_encrypted_and_only_its_holder_reads_it()
    {
        using (var key = RSA.Create(2048))
        {
            var request = new CertificateRequest("CN=CoachHub keys", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            await File.WriteAllBytesAsync(_certificatePath, certificate.Export(X509ContentType.Pfx, "secret"));
        }
        var configured = Certificate(_certificatePath, "secret");
        string link;
        await using (var before = Host(configured)) link = Protector(before).Protect("invitation");

        await using var after = Host(configured);
        Assert.Equal("invitation", Protector(after).Unprotect(link));
        await using var without = Host();
        Assert.ThrowsAny<CryptographicException>(() => Protector(without).Unprotect(link));

        await using var db = _database.CreateContext();
        // The database holds no usable key: neither host stored one in the clear while a certificate was set.
        var first = await db.Set<DataProtectionKey>().OrderBy(x => x.Id).FirstAsync();
        Assert.Contains("EncryptedData", first.Xml);
        Assert.DoesNotContain("<value>", first.Xml);
    }

    [Fact]
    public void An_unreadable_certificate_stops_startup() =>
        Assert.Throws<InvalidOperationException>(() => Host(Certificate(_certificatePath + ".missing", "secret")));

    [Theory]
    [InlineData("Production", "", 1)]
    [InlineData("Staging", "", 1)]
    [InlineData("Production", "/keys/coachhub.pfx", 0)]
    [InlineData("Development", "", 0)]
    public void Unencrypted_keys_are_reported_outside_development(string environment, string certificatePath, int warnings)
    {
        var logger = new CountingLogger();
        KeyProtection.WarnIfUnencrypted(Configuration(Certificate(certificatePath, "")), new Environment(environment), logger);
        Assert.Equal(warnings, logger.Warnings);
    }

    private ServiceProvider Host(Dictionary<string, string?>? settings = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<CoachHubDbContext>(options => options.UseSqlServer(_database.ConnectionString));
        services.AddKeyProtection(Configuration(settings ?? []));
        return services.BuildServiceProvider();
    }

    private static IDataProtector Protector(IServiceProvider host) =>
        host.GetRequiredService<IDataProtectionProvider>().CreateProtector("links");

    private static Dictionary<string, string?> Certificate(string path, string password) =>
        new() { ["DataProtection:CertificatePath"] = path, ["DataProtection:CertificatePassword"] = password };

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class CountingLogger : ILogger
    {
        public int Warnings { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Warnings++;
        }
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "CoachHub.API";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
