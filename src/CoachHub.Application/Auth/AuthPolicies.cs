namespace CoachHub.Application.Auth;

/// <summary>Authorization policy names. Tenant isolation is enforced separately by the data layer.</summary>
public static class AuthPolicies
{
    public const string AdminOnly = "AdminOnly";
    /// <summary>A coach's own workspace: clients, plans, check-ins, billing, chat. Administrators are refused (P25).</summary>
    public const string CoachOnly = "CoachOnly";

    /// <summary>
    /// The few areas both use, such as the catalogs: an administrator reaches the platform's own rows, a coach the
    /// platform's and their own. Anything about a client is <see cref="CoachOnly"/>.
    /// </summary>
    public const string CoachOrAdmin = "CoachOrAdmin";

    public const string ClientOnly = "ClientOnly";

    /// <summary>Any signed-in account (self-service such as /me); data access stays tenant-filtered.</summary>
    public const string AnyRole = "AnyRole";
}
