namespace Infraestrutura;

public record Evento(
    Guid Id, string Tipo, Guid FilaId, DateTime Em,
    Guid? SenhaId = null, Guid? UsuarioId = null, string? Codigo = null,
    Guid? ProximoUsuarioId = null, string? ProximoCodigo = null, string? Guiche = null,
    Guid? AtendenteId = null, string? Atendente = null, DateTime? EmitidaEm = null);
