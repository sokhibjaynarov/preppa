namespace Oshpazim.Domain.Platform;

/// <summary>Who made an audited change.</summary>
public enum AuditActorType
{
    Owner,
    Support,
    Cook,
    Courier,

    /// <summary>A job or another automatic process.</summary>
    System,
}
