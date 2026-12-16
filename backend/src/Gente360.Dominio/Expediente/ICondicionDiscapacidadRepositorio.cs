namespace Gente360.Dominio.Expediente;

public interface ICondicionDiscapacidadRepositorio
{
    Task<CondicionDiscapacidad?> ObtenerDePersonaAsync(long institucionId, long personaId, CancellationToken ct = default);

    /// <summary>Upsert de la unica fila por persona (la clave la fijan institucion+persona de <paramref name="c"/>); con bitacora.</summary>
    Task GuardarAsync(long institucionId, CondicionDiscapacidad c, long actorId, CancellationToken ct = default);
}
