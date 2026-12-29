namespace Preppa.Domain.Orders;

/// <summary>Where an order began, when that is known; an ordinary one has none.</summary>
public enum OrderSource
{
    /// <summary>A cart from the cook's public site (<see cref="Cooks.WebCart"/>).</summary>
    Site,
}
