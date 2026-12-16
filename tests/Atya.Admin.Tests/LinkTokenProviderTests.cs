using Atya.Admin.Identity;
using AwesomeAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Atya.Admin.Tests;

/// <summary>The providers of the emailed links, registered as the platform registers them, without a database.</summary>
public sealed class LinkTokenProviderTests
{
    private const string Purpose = "Invitation";

    private static readonly string[] AllProviders = ["AtyaInvitation", "AtyaPasswordReset", "AtyaEmailConfirmation"];

    public static TheoryData<string> Providers => [.. AllProviders];

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_token_is_valid_for_its_user_and_purpose_only(string provider)
    {
        await using ServiceProvider services = Services();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser alice = NewUser();

        string token = await users.GenerateUserTokenAsync(alice, provider, Purpose);

        (await users.VerifyUserTokenAsync(alice, provider, Purpose, token)).Should().BeTrue();
        (await users.VerifyUserTokenAsync(alice, provider, "Other", token)).Should().BeFalse("wrong purpose");
        (await users.VerifyUserTokenAsync(NewUser(alice.SecurityStamp), provider, Purpose, token)).Should().BeFalse("wrong user");
        foreach (string other in AllProviders.Where(o => o != provider))
        {
            (await users.VerifyUserTokenAsync(alice, other, Purpose, token)).Should().BeFalse($"{other} did not issue it");
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_damaged_token_or_a_changed_security_stamp_ends_it(string provider)
    {
        await using ServiceProvider services = Services();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser alice = NewUser();
        string token = await users.GenerateUserTokenAsync(alice, provider, Purpose);

        byte[] bytes = Convert.FromBase64String(token);
        bytes[^1] ^= 1;
        (await users.VerifyUserTokenAsync(alice, provider, Purpose, Convert.ToBase64String(bytes))).Should().BeFalse("tampered");
        (await users.VerifyUserTokenAsync(alice, provider, Purpose, "garbage")).Should().BeFalse();

        alice.SecurityStamp = Guid.NewGuid().ToString();
        (await users.VerifyUserTokenAsync(alice, provider, Purpose, token)).Should().BeFalse("the stamp changed");
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_expired_token_is_refused(string provider)
    {
        // Identity reads the system clock, so expiry is tested with a lifetime that has already passed.
        await using ServiceProvider services = Services(collection =>
        {
            collection.PostConfigure<InvitationTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMinutes(-1));
            collection.PostConfigure<PasswordResetTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMinutes(-1));
            collection.PostConfigure<EmailConfirmationTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMinutes(-1));
        });
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser alice = NewUser();

        string token = await users.GenerateUserTokenAsync(alice, provider, Purpose);

        (await users.VerifyUserTokenAsync(alice, provider, Purpose, token)).Should().BeFalse();
    }

    [Fact]
    public void Each_provider_has_its_name_and_the_configured_lifetime()
    {
        using ServiceProvider defaults = Services();
        Lifetimes(defaults).Should().Equal(
            ("AtyaInvitation", TimeSpan.FromHours(72)),
            ("AtyaPasswordReset", TimeSpan.FromMinutes(60)),
            ("AtyaEmailConfirmation", TimeSpan.FromHours(24)));

        using ServiceProvider configured = Services(collection => collection.Configure<AdminOptions>(o =>
        {
            o.Security.InvitationLifetimeHours = 1;
            o.Security.PasswordResetLifetimeMinutes = 180;
            o.Security.EmailConfirmationLifetimeHours = 0; // at least one
        }));
        Lifetimes(configured).Select(l => l.Lifetime).Should().Equal(TimeSpan.FromHours(1), TimeSpan.FromMinutes(180), TimeSpan.FromHours(1));
    }

    private static (string Name, TimeSpan Lifetime)[] Lifetimes(ServiceProvider services)
    {
        DataProtectionTokenProviderOptions[] options =
        [
            services.GetRequiredService<IOptions<InvitationTokenProviderOptions>>().Value,
            services.GetRequiredService<IOptions<PasswordResetTokenProviderOptions>>().Value,
            services.GetRequiredService<IOptions<EmailConfirmationTokenProviderOptions>>().Value,
        ];
        return [.. options.Select(o => (o.Name, o.TokenLifespan))];
    }

    private static ServiceProvider Services(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddOptions<AdminOptions>();
        services.AddSingleton<IUserStore<AdminUser>, StampStore>();
        services.AddIdentityCore<AdminUser>().AddAdminLinkTokenProviders();
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static AdminUser NewUser(string? stamp = null) =>
        new() { Id = Guid.NewGuid(), UserName = "alice@example.test", SecurityStamp = stamp ?? Guid.NewGuid().ToString() };

    /// <summary>Only what issuing and checking a token reads: the id and the security stamp.</summary>
    private sealed class StampStore : IUserSecurityStampStore<AdminUser>
    {
        public Task<string> GetUserIdAsync(AdminUser user, CancellationToken cancellationToken) => Task.FromResult(user.Id.ToString());

        public Task<string?> GetSecurityStampAsync(AdminUser user, CancellationToken cancellationToken) => Task.FromResult(user.SecurityStamp);

        public Task SetSecurityStampAsync(AdminUser user, string stamp, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string?> GetUserNameAsync(AdminUser user, CancellationToken cancellationToken) => Task.FromResult(user.UserName);

        public Task SetUserNameAsync(AdminUser user, string? userName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string?> GetNormalizedUserNameAsync(AdminUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedUserName);

        public Task SetNormalizedUserNameAsync(AdminUser user, string? normalizedName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult> CreateAsync(AdminUser user, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult> UpdateAsync(AdminUser user, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult> DeleteAsync(AdminUser user, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AdminUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AdminUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}
