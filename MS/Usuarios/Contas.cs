using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using Dapper;
using Infraestrutura;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Usuarios;

public record Cadastro(string Nome, string Email, string Senha);
public record Credenciais(string Email, string Senha);
public record Perfil(string Nome);
public record Conta(Guid Id, string Nome, string Email, string Papel, string SenhaHash)
{
    public object PerfilPublico() => new { Id, Nome, Email, Papel };
}

public sealed class Contas(NpgsqlDataSource banco, PasswordHasher<string> senhas, IConfiguration config)
{
    private static string EmailNormalizado(string? email) => email?.Trim().ToLowerInvariant() ?? "";

    public async Task<IResult> Cadastrar(Cadastro cadastro, string papel)
    {
        var email = EmailNormalizado(cadastro.Email);
        if (!Plataforma.NomeValido(cadastro.Nome) || email.Length > 254 ||
            !MailAddress.TryCreate(email, out var endereco) || endereco.Address != email ||
            cadastro.Senha?.Length is not (>= 8 and <= 128))
            return Results.BadRequest(new { erro = "Informe nome, e-mail válido e senha de 8 a 128 caracteres." });

        var hash = senhas.HashPassword(email, cadastro.Senha);
        await using var db = await banco.OpenConnectionAsync();
        var id = await db.QuerySingleOrDefaultAsync<Guid?>("""
            insert into usuarios (nome, email, senha_hash, papel) values (@nome, @email, @hash, @papel)
            on conflict (email) do nothing returning id
            """, new { nome = cadastro.Nome.Trim(), email, hash, papel });
        return id is null ? Results.Conflict(new { erro = "Este e-mail já possui cadastro." })
            : Results.Created("/api/usuarios/me", new { id });
    }

    public async Task CriarGestorInicial()
    {
        var email = EmailNormalizado(config.Obrigatorio("ADMIN_EMAIL"));
        var senha = config.Obrigatorio("ADMIN_PASSWORD");
        if (senha.Length is < 8 or > 128 || !MailAddress.TryCreate(email, out _))
            throw new InvalidOperationException("Confira ADMIN_EMAIL e ADMIN_PASSWORD.");
        var resultado = await Cadastrar(new("Gestão", email, senha), "gestor");
        if (resultado is IStatusCodeHttpResult { StatusCode: 400 })
            throw new InvalidOperationException("Cadastro inicial inválido.");
    }

    public async Task<IResult> Entrar(Credenciais credenciais)
    {
        if (credenciais.Senha?.Length is not (>= 1 and <= 128)) return Results.Unauthorized();
        var email = EmailNormalizado(credenciais.Email);
        await using var db = await banco.OpenConnectionAsync();
        var conta = await db.QuerySingleOrDefaultAsync<Conta>(
            "select id, nome, email, papel, senha_hash from usuarios where email = @email", new { email });
        if (conta is null || senhas.VerifyHashedPassword(email, conta.SenhaHash, credenciais.Senha)
            == PasswordVerificationResult.Failed) return Results.Unauthorized();

        return Sessao(conta);
    }

    private IResult Sessao(Conta conta)
    {
        var jwt = new JwtSecurityToken(Plataforma.Emissor, Plataforma.Publico,
            [new("sub", conta.Id.ToString()), new("name", conta.Nome), new("role", conta.Papel)],
            expires: DateTime.UtcNow.AddHours(8),
            signingCredentials: new SigningCredentials(config.Chave(), SecurityAlgorithms.HmacSha256));
        return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(jwt), usuario = conta.PerfilPublico() });
    }

    public async Task<IResult> PerfilAtual(ClaimsPrincipal usuario)
    {
        await using var db = await banco.OpenConnectionAsync();
        var conta = await db.QuerySingleAsync<Conta>(
            "select id, nome, email, papel, senha_hash from usuarios where id = @id", new { id = usuario.UsuarioId() });
        return Results.Ok(conta.PerfilPublico());
    }

    public async Task<IResult> Renomear(Perfil perfil, ClaimsPrincipal usuario)
    {
        if (!Plataforma.NomeValido(perfil.Nome)) return Results.BadRequest(new { erro = "Nome inválido." });
        await using var db = await banco.OpenConnectionAsync();
        var conta = await db.QuerySingleAsync<Conta>("""
            update usuarios set nome = @nome where id = @id returning id, nome, email, papel, senha_hash
            """,
            new { id = usuario.UsuarioId(), nome = perfil.Nome.Trim() });
        return Sessao(conta);
    }
}
