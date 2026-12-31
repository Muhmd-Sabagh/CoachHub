using System.Text.Json.Serialization;
namespace CoachHub.Application.Common.Tenancy;

/// <summary>How much coach-owned (tenant) data the current caller may see.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TenantScope>))]
public enum TenantScope
{
    /// <summary>No tenant restriction: background and system work only, never a signed-in person.</summary>
    Unrestricted,

    /// <summary>
    /// A platform administrator (P25): the platform's own rows only. No coach-owned row matches, so an administrator
    /// never reads or writes a client's data.
    /// </summary>
    Platform,

    /// <summary>A coach sees only their own tenant.</summary>
    Coach,

    /// <summary>A client sees only their own records inside their coach's tenant.</summary>
    Client,

    /// <summary>An anonymous caller sees no tenant data.</summary>
    None
}

/// <summary>The caller on whose behalf the current unit of work runs.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    string? DisplayName { get; }
    string? Role { get; }
    TenantScope Scope { get; }
    Guid? CoachId { get; }
    Guid? ClientId { get; }
    bool IsAdministrator { get; }
}
