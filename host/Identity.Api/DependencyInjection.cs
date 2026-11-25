using System.Text;
using Identity.Application;
using Identity.Infrastructure.Cache;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Persistence.ReadModel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;

namespace Identity.Api;

internal static class DependencyInjection
{
    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddApplication();
        services.AddPersistence(configuration);
        services.AddReadModel(configuration);
        services.AddCache(configuration);
        services.AddApiAuthentication(configuration);
        services.AddApiHealthChecks(configuration);

        services.AddProblemDetails();
        services.AddExceptionHandler<ValidationExceptionHandler>();

        return services;
    }

    private static IServiceCollection AddApiAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var signingKey = Required(configuration, "Jwt:SigningKey");

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = Required(configuration, "Jwt:Issuer"),
                    ValidateAudience = true,
                    ValidAudience = Required(configuration, "Jwt:Audience"),
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });

        services.AddAuthorization();

        return services;
    }

    private static IServiceCollection AddApiHealthChecks(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHealthChecks()
            .AddNpgSql(Required(configuration, "ConnectionStrings:WriteDb"), name: "postgres",
                tags: new[] { "ready" }, timeout: TimeSpan.FromSeconds(3))
            .AddMongoDb(provider => provider.GetRequiredService<IMongoClient>(), name: "mongo",
                tags: new[] { "ready" }, timeout: TimeSpan.FromSeconds(3))
            .AddRedis(Required(configuration, "ConnectionStrings:Redis"), name: "redis",
                tags: new[] { "ready" }, timeout: TimeSpan.FromSeconds(3));

        return services;
    }

    private static string Required(IConfiguration configuration, string key)
        => configuration[key]
           ?? throw new InvalidOperationException("Configuration '" + key + "' is not set.");
}
