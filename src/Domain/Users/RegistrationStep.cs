namespace Oshpazim.Domain.Users;

/// <summary>What the platform bot is waiting for in a cook's registration (SPEC "Oshpaz paneli" 1).</summary>
public enum RegistrationStep
{
    Name,
    Phone,
    District,
    Photo,
}
