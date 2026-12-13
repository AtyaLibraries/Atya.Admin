using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atya.Admin;

/// <summary>
/// Keeps the Data Protection keys in the admin database, optionally encrypted with a certificate (<c>Admin:DataProtection</c>).
/// Configuration is not available while services are registered, so everything is decided when the options are first read.
/// </summary>
internal static class AdminDataProtection
{
    public static void Add(IServiceCollection services)
    {
        services.AddDataProtection();
        services.AddSingleton<AdminKeyCertificate>();

        services.AddOptions<DataProtectionOptions>().Configure<IOptions<AdminOptions>>((options, admin) =>
        {
            AdminDataProtectionOptions settings = admin.Value.DataProtection;
            if (settings.PersistKeysToDatabase)
            {
                options.ApplicationDiscriminator = string.IsNullOrWhiteSpace(settings.ApplicationName)
                    ? AdminDataProtectionOptions.DefaultApplicationName
                    : settings.ApplicationName;
            }
        });

        // What PersistKeysToDbContext and ProtectKeysWithCertificate set, but only when the options ask for it.
        services.AddOptions<KeyManagementOptions>().Configure<IServiceProvider, IOptions<AdminOptions>, AdminKeyCertificate, ILoggerFactory>(
            (options, provider, admin, certificate, loggerFactory) =>
            {
                if (!admin.Value.DataProtection.PersistKeysToDatabase)
                {
                    return;
                }

                options.XmlRepository = new EntityFrameworkCoreXmlRepository<AdminIdentityDbContext>(provider, loggerFactory);
                if (certificate.Value is { } value)
                {
                    options.XmlEncryptor = new CertificateXmlEncryptor(value, loggerFactory);
                }
            });

        AddDecryption(services);
    }

    // UnprotectKeysWithAnyCertificate needs the certificate at registration time, before configuration exists, and the options type it
    // fills is not public. So: take that type from what the method registers, and run the method again once the certificate is known.
    /// <summary>Whether certificate decryption could be wired; false only if ASP.NET Core changed its internal options type.</summary>
    internal static bool CertificateDecryptionSupported { get; private set; } = true;

    private static void AddDecryption(IServiceCollection services)
    {
        var probe = new ServiceCollection();
        probe.AddDataProtection().UnprotectKeysWithAnyCertificate();
        Type? decryptionOptions = probe
            .Select(descriptor => descriptor.ServiceType)
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IConfigureOptions<>))
            .Select(type => type.GenericTypeArguments[0])
            .SingleOrDefault(type => type.Name == "XmlKeyDecryptionOptions");

        // Only apps with a certificate depend on this internal type: if a future ASP.NET Core renames it, they fail with ADM0023, nobody else.
        CertificateDecryptionSupported = decryptionOptions is not null;
        if (decryptionOptions is null)
        {
            return;
        }

        services.AddSingleton(
            typeof(IConfigureOptions<>).MakeGenericType(decryptionOptions),
            typeof(AdminKeyDecryptionSetup<>).MakeGenericType(decryptionOptions));
    }
}

/// <summary>Lets keys encrypted with the configured certificate be read again, also when it is a file that is in no certificate store.</summary>
internal sealed class AdminKeyDecryptionSetup<TOptions>(AdminKeyCertificate certificate) : IConfigureOptions<TOptions>
    where TOptions : class
{
    public void Configure(TOptions options)
    {
        if (certificate.Value is not { } value)
        {
            return;
        }

        var registration = new ServiceCollection();
        registration.AddDataProtection().UnprotectKeysWithAnyCertificate(value);
        foreach (ServiceDescriptor descriptor in registration.Where(d => d.ServiceType == typeof(IConfigureOptions<TOptions>)))
        {
            if (descriptor.ImplementationInstance is IConfigureOptions<TOptions> setup)
            {
                setup.Configure(options);
            }
        }
    }
}

/// <summary>The certificate that encrypts the keys, loaded once. Reading <see cref="Value"/> throws <c>ADM0023</c> when it cannot be used.</summary>
internal sealed class AdminKeyCertificate : IDisposable
{
    private readonly Lazy<X509Certificate2?> certificate;

    public AdminKeyCertificate(IOptions<AdminOptions> options, IHostEnvironment environment) =>
        certificate = new Lazy<X509Certificate2?>(() => Load(options.Value.DataProtection, environment.ContentRootPath));

    /// <summary>The certificate, or <see langword="null"/> when none is configured or the keys are not kept in the database.</summary>
    public X509Certificate2? Value => certificate.Value;

    public void Dispose()
    {
        if (certificate.IsValueCreated)
        {
            certificate.Value?.Dispose();
        }
    }

    private static X509Certificate2? Load(AdminDataProtectionOptions settings, string contentRoot)
    {
        if (!settings.PersistKeysToDatabase || !settings.HasCertificate)
        {
            return null;
        }

        if (!AdminDataProtection.CertificateDecryptionSupported)
        {
            throw Invalid("This version of ASP.NET Core does not let the platform read certificate-encrypted keys. Remove the certificate settings or update Atya.Admin.");
        }

        if (!string.IsNullOrWhiteSpace(settings.CertificatePath) && !string.IsNullOrWhiteSpace(settings.CertificateThumbprint))
        {
            throw Invalid("Set 'Admin:DataProtection:CertificatePath' or 'Admin:DataProtection:CertificateThumbprint', not both.");
        }

        X509Certificate2 loaded = !string.IsNullOrWhiteSpace(settings.CertificatePath)
            ? FromFile(Path.GetFullPath(settings.CertificatePath, contentRoot), settings.CertificatePassword)
            : FromStore(settings.CertificateThumbprint!);

        string? problem = null;
        if (!loaded.HasPrivateKey)
        {
            problem = "has no private key, so the keys it encrypts could not be read back";
        }
        else
        {
            using RSA? rsa = loaded.GetRSAPublicKey();
            if (rsa is null)
            {
                problem = "does not use an RSA key";
            }
        }

        if (problem is not null)
        {
            string subject = loaded.Subject;
            loaded.Dispose();
            throw Invalid($"The Data Protection certificate '{subject}' {problem}.");
        }

        return loaded;
    }

    private static X509Certificate2 FromFile(string path, string? password)
    {
        if (!File.Exists(path))
        {
            throw Invalid($"The Data Protection certificate file '{path}' does not exist.");
        }

        try
        {
            return X509CertificateLoader.LoadPkcs12FromFile(path, password);
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            // The loader's message never contains the password.
            throw Invalid($"The Data Protection certificate file '{path}' could not be opened (wrong password, or not a PFX file): {exception.Message}");
        }
    }

    private static X509Certificate2 FromStore(string thumbprint)
    {
        // Thumbprints copied from the Windows certificate dialog contain spaces and an invisible left-to-right mark.
        string wanted = new([.. thumbprint.Where(char.IsAsciiHexDigit)]);
        foreach (StoreLocation location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            try
            {
                using var store = new X509Store(StoreName.My, location);
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                X509Certificate2Collection found = store.Certificates.Find(X509FindType.FindByThumbprint, wanted, validOnly: false);
                if (found.Count > 0)
                {
                    return found[0];
                }
            }
            catch (CryptographicException)
            {
                // The store does not exist or cannot be opened on this system (LocalMachine\My on Linux).
            }
        }

        throw Invalid($"No certificate with the thumbprint '{wanted}' is in CurrentUser\\My or LocalMachine\\My.");
    }

    private static AdminConfigurationException Invalid(string reason) => new(AdminErrorIds.InvalidDataProtectionCertificate, reason);
}
