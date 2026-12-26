using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CoachHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoachHub.Infrastructure.Security;

/// <summary>The optional certificate (PKCS #12, with its private key) that encrypts the stored keys.</summary>
public sealed class KeyProtectionOptions
{
    public const string SectionName = "DataProtection";
    public string CertificatePath { get; init; } = string.Empty;
    public string CertificatePassword { get; init; } = string.Empty;
}

/// <summary>
/// The ASP.NET Core Data Protection keys that sign invitation and password-reset links. They live in the database under
/// a fixed application name, so a link still works after a redeploy to another host or folder. The whole setup is
/// here: moving the keys to a key vault changes only this class.
/// </summary>
public static class KeyProtection
{
    /// <summary>Never change it: every pending link would stop working.</summary>
    public const string ApplicationName = "CoachHub";

    public static IServiceCollection AddKeyProtection(this IServiceCollection services, IConfiguration configuration)
    {
        var keys = services.AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToDbContext<CoachHubDbContext>();
        if (Options(configuration) is { CertificatePath.Length: > 0 } options)
            keys.ProtectKeysWithCertificate(LoadCertificate(options));
        return services;
    }

    /// <summary>Without a certificate the keys are readable in the database and in every backup of it.</summary>
    public static void WarnIfUnencrypted(IConfiguration configuration, IHostEnvironment environment, ILogger logger)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing")) return;
        if (Options(configuration).CertificatePath.Length > 0) return;
        logger.LogWarning(
            "The keys that sign invitation and password-reset links are stored unencrypted in the database and its backups. " +
            "Set DataProtection:CertificatePath and DataProtection:CertificatePassword to encrypt them.");
    }

    private static KeyProtectionOptions Options(IConfiguration configuration) =>
        configuration.GetSection(KeyProtectionOptions.SectionName).Get<KeyProtectionOptions>() ?? new KeyProtectionOptions();

    private static X509Certificate2 LoadCertificate(KeyProtectionOptions options)
    {
        try
        {
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(options.CertificatePath, options.CertificatePassword);
            if (certificate.HasPrivateKey) return certificate;
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The DataProtection certificate cannot be read. Check its path and password.", exception);
        }
        throw new InvalidOperationException("The DataProtection certificate has no private key, so stored keys could not be read back.");
    }
}

public sealed class DataProtectionKeyConfiguration : IEntityTypeConfiguration<DataProtectionKey>
{
    public void Configure(EntityTypeBuilder<DataProtectionKey> builder)
    {
        builder.ToTable("DataProtectionKeys");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.FriendlyName).HasMaxLength(200);
    }
}
