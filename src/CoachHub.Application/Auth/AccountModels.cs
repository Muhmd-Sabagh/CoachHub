namespace CoachHub.Application.Auth;

/// <summary>An Administrator's login account.</summary>
public sealed record AccountResponse(
    Guid Id,
    string Email,
    string UserName,
    string DisplayName,
    bool IsActive);

/// <summary>
/// Creates an Administrator account. Coach accounts are created together with their coach, and a client's login by
/// their coach's invitation.
/// </summary>
/// <param name="UserName">Optional login name; defaults to the email address.</param>
public sealed record CreateAccountInput(string Email, string? UserName, string DisplayName, string? Password);

public sealed record UpdateAccountInput(string DisplayName, bool IsActive);
public sealed record PasswordResetRequest(string Email);
public sealed record PasswordResetInput(string Email, string Token, string NewPassword);

public interface IAccountService
{
    Task<IReadOnlyList<AccountResponse>> ListAsync(CancellationToken token);
    Task<AccountResponse> CreateAsync(CreateAccountInput input, CancellationToken token);
    Task<AccountResponse> UpdateAsync(Guid id, UpdateAccountInput input, CancellationToken token);
    Task RequestPasswordResetAsync(string email, CancellationToken token);
    Task ResetPasswordAsync(PasswordResetInput input, CancellationToken token);
}
