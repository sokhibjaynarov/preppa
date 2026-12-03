using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Oshpazim.Infrastructure.Persistence.Conventions;
using AspNetCoreCorsOptions = Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions;

namespace Oshpazim.Api.Auth;

public static class AuthServiceCollectionExtensions
{
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan PreflightMaxAge = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Who may call the API and how it answers them: JWT bearer authentication, the authorization policies,
    /// CORS for the platform's own origins, ProblemDetails errors and snake_case enum values in JSON.
    /// </summary>
    public static IServiceCollection AddOshpazimAuth(this IServiceCollection services)
    {
        services.AddOptions<AuthOptions>()
            .BindConfiguration(AuthOptions.SectionName)
            .Validate(options => options.HasValidSigningKey, AuthOptions.InvalidSigningKeyMessage)
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<JwtIssuer>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthOptions>>((jwt, auth) => ConfigureJwtBearer(jwt, auth.Value));

        services.AddAuthorizationBuilder().AddOshpazimPolicies();

        services.AddOptions<CorsOptions>().BindConfiguration(CorsOptions.SectionName);
        services.AddCors();
        services.AddOptions<AspNetCoreCorsOptions>()
            .Configure<IOptions<CorsOptions>>((cors, allowed) => cors.AddDefaultPolicy(policy => policy
                .WithOrigins(allowed.Value.GetOrigins())
                .AllowAnyHeader()
                .AllowAnyMethod()
                .SetPreflightMaxAge(PreflightMaxAge)));

        // Error responses with no body (401, 403, 404) get a generic ProblemDetails body (UseStatusCodePages).
        services.AddProblemDetails();
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(
            new JsonStringEnumConverter(new DatabaseEnumNamingPolicy(), allowIntegerValues: false)));

        return services;
    }

    private static void ConfigureJwtBearer(JwtBearerOptions jwt, AuthOptions auth)
    {
        // Claims keep their JWT names ("sub", "role", "cook_id") instead of being mapped to WS-* URIs.
        jwt.MapInboundClaims = false;

        // No failure reason (expired, bad signature) in WWW-Authenticate: clients only learn "401".
        jwt.IncludeErrorDetails = false;

        jwt.Events = new JwtBearerEvents { OnTokenValidated = AdminTokenRevalidation.ValidateAsync };

        jwt.TokenValidationParameters =new TokenValidationParameters
        {
            ValidIssuer = auth.Issuer,
            ValidAudiences = [Audiences.MiniApp, Audiences.Admin],
            IssuerSigningKey = auth.CreateSigningKey(),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = ClockSkew,
            NameClaimType = AuthClaims.Subject,
            RoleClaimType = AuthClaims.Role,
        };
    }

    /// <summary>Enum names as the database stores them (<see cref="SnakeCaseEnum"/>): <c>PastDue</c> is <c>"past_due"</c>.</summary>
    private sealed class DatabaseEnumNamingPolicy : JsonNamingPolicy
    {
        public override string ConvertName(string name) => SnakeCaseEnum.ToSnakeCase(name);
    }
}
