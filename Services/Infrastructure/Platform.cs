using System.Security.Claims;
using System.Text;
using Dapper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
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
        builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = 16 * 1024);
        var origins = config.RequiredValue("FrontendOrigins").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
            .WithOrigins(origins)
            .WithHeaders("Authorization", "Content-Type")
            .WithMethods("GET", "POST", "PUT", "DELETE")));
        var connection = PostgresConnection(config);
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

    private static NpgsqlConnectionStringBuilder PostgresConnection(IConfiguration config) => new()
    {
        Host = config.RequiredValue("Postgres:Host"),
        Port = config.GetRequiredSection("Postgres:Port").Get<int>(),
        Database = config.RequiredValue("Postgres:Database"),
        Username = config.RequiredValue("Postgres:Username"),
        Password = config.RequiredValue("Postgres:Password")
    };

    public static async Task InitializeApi(this WebApplication app, bool useOutbox = false)
    {
        var dataSource = app.Services.GetRequiredService<NpgsqlDataSource>();
        if (app.Configuration["Postgres:MaintenanceDatabase"] is { Length: > 0 } maintenanceDatabase)
            await EnsureDatabaseExists(PostgresConnection(app.Configuration), maintenanceDatabase);

        await using var db = await dataSource.OpenConnectionAsync();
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
        app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/health", () => Results.Ok());
    }

    private static async Task EnsureDatabaseExists(NpgsqlConnectionStringBuilder connection, string maintenanceDatabase)
    {
        var database = connection.Database!;
        connection.Database = maintenanceDatabase;
        connection.Pooling = false;
        await using var db = new NpgsqlConnection(connection.ConnectionString);
        await db.OpenAsync();
        await db.ExecuteAsync("select pg_advisory_lock(9018)");
        var exists = await db.ExecuteScalarAsync<bool>(
            "select exists (select 1 from pg_database where datname = @database)", new { database });
        if (!exists)
        {
            using var commandBuilder = new NpgsqlCommandBuilder();
            await db.ExecuteAsync($"create database {commandBuilder.QuoteIdentifier(database)}");
        }
    }

    public static Guid UserId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
    public static bool IsValidName(string? text) => text?.Trim().Length is >= 2 and <= 80;
}
