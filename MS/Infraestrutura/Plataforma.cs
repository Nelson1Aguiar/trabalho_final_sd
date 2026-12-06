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

namespace Infraestrutura;

public static class Plataforma
{
    public const string Emissor = "fila";
    public const string Publico = "plataforma";
    public const string Equipe = "equipe";
    public const string Gestao = "gestao";

    public static string Obrigatorio(this IConfiguration config, string nome) =>
        config[nome] is { Length: > 0 } valor ? valor : throw new InvalidOperationException($"Configure {nome}.");

    public static SymmetricSecurityKey Chave(this IConfiguration config)
    {
        var bytes = Encoding.UTF8.GetBytes(config.Obrigatorio("JWT_SECRET"));
        if (bytes.Length < 32) throw new InvalidOperationException("JWT_SECRET precisa de 32 bytes.");
        return new SymmetricSecurityKey(bytes);
    }

    public static void AdicionarApi(this WebApplicationBuilder builder, string banco)
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        var config = builder.Configuration;
        var conexao = new NpgsqlConnectionStringBuilder
        {
            Host = config["POSTGRES_HOST"] ?? "postgres",
            Port = config.GetValue("POSTGRES_PORT", 5432),
            Database = banco,
            Username = config["POSTGRES_USER"] ?? "plataforma",
            Password = config.Obrigatorio("POSTGRES_PASSWORD")
        };
        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(conexao.ConnectionString));
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new()
            {
                ValidateIssuer = true, ValidIssuer = Emissor,
                ValidateAudience = true, ValidAudience = Publico,
                ValidateLifetime = true, ClockSkew = TimeSpan.Zero,
                ValidateIssuerSigningKey = true, IssuerSigningKey = config.Chave(),
                RoleClaimType = "role", NameClaimType = "name"
            };
        });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(Equipe, policy => policy.RequireRole("gestor", "atendente"));
            options.AddPolicy(Gestao, policy => policy.RequireRole("gestor"));
        });
        builder.Services.AddProblemDetails();
    }

    public static async Task PrepararApi(this WebApplication app, bool comEventos = false)
    {
        await using var db = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.ExecuteAsync("select pg_advisory_xact_lock(9017)", transaction: tx);
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "schema.sql"));
        await db.ExecuteAsync(sql, transaction: tx);
        if (comEventos) await db.ExecuteAsync(Outbox.Esquema, transaction: tx);
        await tx.CommitAsync();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/health", () => Results.Ok());
    }

    public static Guid UsuarioId(this ClaimsPrincipal usuario) => Guid.Parse(usuario.FindFirstValue("sub")!);
    public static bool NomeValido(string? texto) => texto?.Trim().Length is >= 2 and <= 80;
}
