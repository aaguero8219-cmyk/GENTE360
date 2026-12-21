namespace Gente360.Dominio.Organigrama;

public enum ResultadoJefatura { Asignada, Solapada, UnidadInvalida, PersonaInvalida, RangoInvalido }

public interface IJefaturaUnidadRepositorio
{
    Task<JefaturaUnidad?> VigenteAsync(long inst, long unidadId, DateOnly fecha, CancellationToken ct);
    Task<IReadOnlyList<JefaturaUnidad>> HistoriaAsync(long inst, long unidadId, CancellationToken ct);
    Task<ResultadoJefatura> AsignarAsync(long inst, long usuarioId, long unidadId, long personaId, DateOnly desde, DateOnly? hasta, string? obs, CancellationToken ct);
    /// <summary>Fija VigenciaHasta de la jefatura (cierre). False si no existe en la institucion o la fecha deja el rango vacio.</summary>
    Task<bool> CerrarAsync(long inst, long usuarioId, long id, DateOnly hasta, CancellationToken ct);
}
