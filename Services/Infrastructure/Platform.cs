using System.Security.Claims;
using System.Text;
using Dapper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Infrastructure;

public static class Platform
{
    public const string Issuer = "queue";
    public const string Audience = "platform";
    public const string Staff = "staff";
    public const string Management = "management";

    public static string RequiredValue(this IConfiguration config, string name) =>
        config[name] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Configure {name}.");

    public static SymmetricSecurityKey SigningKey(this IConfiguration config)
    {
        var bytes = Encoding.UTF8.GetBytes(config.RequiredValue("Jwt:SigningKey"));
        if (bytes.Length < 32) throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes long.");
        return new SymmetricSecurityKey(bytes);
    }

    public static void AddApiServices(this WebApplicationBuilder builder)
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        var config = builder.Configuration;
        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = config.RequiredValue("Postgres:Host"),
            Port = config.GetRequiredSection("Postgres:Port").Get<int>(),
            Database = config.RequiredValue("Postgres:Database"),
            Username = config.RequiredValue("Postgres:Username"),
            Password = config.RequiredValue("Postgres:Password")
        };
        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connection.ConnectionString));
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new()
            {
                ValidateIssuer = true, ValidIssuer = Issuer,
                ValidateAudience = true, ValidAudience = Audience,
                ValidateLifetime = true, ClockSkew = TimeSpan.Zero,
                ValidateIssuerSigningKey = true, IssuerSigningKey = config.SigningKey(),
                RoleClaimType = "role", NameClaimType = "name"
            };
        });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(Staff, policy => policy.RequireRole("manager", "agent"));
            options.AddPolicy(Management, policy => policy.RequireRole("manager"));
        });
        builder.Services.AddProblemDetails();
    }

    public static async Task InitializeApi(this WebApplication app, bool useOutbox = false)
    {
        await using var db = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.ExecuteAsync("select pg_advisory_xact_lock(9017)", transaction: tx);
        foreach (var fileName in new[] { "lifecycle.sql", "schema.sql" })
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, fileName));
            await db.ExecuteAsync(sql, transaction: tx);
        }
        if (useOutbox) await db.ExecuteAsync(Outbox.Schema, transaction: tx);
        await tx.CommitAsync();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/health", () => Results.Ok());
    }

    public static Guid UserId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
    public static bool IsValidName(string? text) => text?.Trim().Length is >= 2 and <= 80;
}
