namespace Oshpazim.Domain.Platform;

/// <summary>Platform-wide setting. <see cref="Value"/> is raw JSON (jsonb).</summary>
public sealed class Setting
{
    public required string Key { get; set; }

    public required string Value { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
