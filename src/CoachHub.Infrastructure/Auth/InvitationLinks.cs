using CoachHub.Application.Common.Exceptions;
using CoachHub.Infrastructure.Auth.Persistence;
using CoachHub.Infrastructure.Clients;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CoachHub.Infrastructure.Auth;

/// <summary>
/// The set-password link of an invitation: a coach invites a client, the administrator invites a coach (P26). It opens
/// the password-reset page and works until a password exists; <c>invite</c> tells the page whom it welcomes.
/// </summary>
public sealed class InvitationLinks(UserManager<User> users, IOptions<AuthExperienceOptions> experience)
{
    public async Task<string> CreateAsync(User user)
    {
        var resetUrl = experience.Value.PasswordResetUrl;
        if (string.IsNullOrWhiteSpace(resetUrl)) throw new InvalidOperationException("The password reset URL is not configured.");
        var token = await users.GenerateUserTokenAsync(user, InvitationTokenProviderOptions.ProviderName, InvitationTokenProviderOptions.Purpose);
        return $"{resetUrl}?email={Uri.EscapeDataString(user.Email!)}&token={Uri.EscapeDataString(token)}&invite={(user.CoachId is null ? "1" : "coach")}";
    }

    /// <summary>Signing in accepts an email or a user name, so neither may match another account's.</summary>
    public async Task EnsureFreeAsync(string login, Guid? exceptUserId)
    {
        if (await users.FindByEmailAsync(login) is { } byEmail && byEmail.Id != exceptUserId ||
            await users.FindByNameAsync(login) is { } byName && byName.Id != exceptUserId)
            throw new ConflictException("Another account already uses this email address.");
    }
}
