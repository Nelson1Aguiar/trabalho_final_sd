using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using Dapper;
using Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Users;

public record Registration(string Name, string Email, string Password);
public record Credentials(string Email, string Password);
public record Profile(string Name);
public record Account(Guid Id, string Name, string Email, string Role, string PasswordHash)
{
    public object PublicProfile() => new { Id, Name, Email, Role };
}

public sealed class Accounts(NpgsqlDataSource dataSource, PasswordHasher<string> passwordHasher, IConfiguration config)
{
    private static string NormalizeEmail(string? email) => email?.Trim().ToLowerInvariant() ?? "";

    public async Task<IResult> Register(Registration registration, string role)
    {
        var email = NormalizeEmail(registration.Email);
        if (!Platform.IsValidName(registration.Name) || email.Length > 254 ||
            !MailAddress.TryCreate(email, out var address) || address.Address != email ||
            registration.Password?.Length is not (>= 8 and <= 128))
            return Results.BadRequest(new { code = "invalid_registration", error = "Enter a name, a valid email address and a password between 8 and 128 characters." });

        var hash = passwordHasher.HashPassword(email, registration.Password);
        await using var db = await dataSource.OpenConnectionAsync();
        var id = await db.QuerySingleOrDefaultAsync<Guid?>("""
            insert into users (name, email, password_hash, role) values (@name, @email, @hash, @role)
            on conflict (email) where deleted_at is null do nothing returning id
            """, new { name = registration.Name.Trim(), email, hash, role });
        return id is null ? Results.Conflict(new { code = "email_taken", error = "An account with this email already exists." })
            : Results.Created("/api/users/me", new { id });
    }

    public async Task EnsureManagerAccount()
    {
        var email = NormalizeEmail(config.RequiredValue("InitialManager:Email"));
        var password = config.RequiredValue("InitialManager:Password");
        if (password.Length is < 8 or > 128 || !MailAddress.TryCreate(email, out _))
            throw new InvalidOperationException("Check InitialManager:Email and InitialManager:Password.");
        await using (var db = await dataSource.OpenConnectionAsync())
        {
            if (await db.ExecuteScalarAsync<bool>("select exists(select 1 from users where email = @email)", new { email }))
                return;
        }
        var result = await Register(new("Gestor", email, password), "manager");
        if (result is IStatusCodeHttpResult { StatusCode: 400 })
            throw new InvalidOperationException("The initial manager account details are invalid.");
    }

    public async Task<IResult> SignIn(Credentials credentials)
    {
        if (credentials.Password?.Length is not (>= 1 and <= 128)) return Results.Unauthorized();
        var email = NormalizeEmail(credentials.Email);
        await using var db = await dataSource.OpenConnectionAsync();
        var account = await db.QuerySingleOrDefaultAsync<Account>(
            "select id, name, email, role, password_hash from users where email = @email and deleted_at is null", new { email });
        if (account is null || passwordHasher.VerifyHashedPassword(email, account.PasswordHash, credentials.Password)
            == PasswordVerificationResult.Failed) return Results.Unauthorized();

        return Session(account);
    }

    private IResult Session(Account account)
    {
        var jwt = new JwtSecurityToken(Platform.Issuer, Platform.Audience,
            [new("sub", account.Id.ToString()), new("name", account.Name), new("role", account.Role)],
            expires: DateTime.UtcNow.AddHours(8),
            signingCredentials: new SigningCredentials(config.SigningKey(), SecurityAlgorithms.HmacSha256));
        return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(jwt), user = account.PublicProfile() });
    }

    public async Task<IResult> GetProfile(ClaimsPrincipal user)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        var account = await db.QuerySingleOrDefaultAsync<Account>(
            "select id, name, email, role, password_hash from users where id = @id and deleted_at is null", new { id = user.UserId() });
        return account is null ? Results.Unauthorized() : Results.Ok(account.PublicProfile());
    }

    public async Task<IResult> Rename(Profile profile, ClaimsPrincipal user)
    {
        if (!Platform.IsValidName(profile.Name)) return Results.BadRequest(new { code = "invalid_name", error = "The name must be between 2 and 80 characters." });
        await using var db = await dataSource.OpenConnectionAsync();
        var account = await db.QuerySingleOrDefaultAsync<Account>("""
            update users set name = @name where id = @id and deleted_at is null returning id, name, email, role, password_hash
            """,
            new { id = user.UserId(), name = profile.Name.Trim() });
        return account is null ? Results.Unauthorized() : Session(account);
    }
}
