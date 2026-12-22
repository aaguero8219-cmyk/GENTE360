namespace Gente360.Dominio.Organigrama;

public enum ResultadoJefatura { Asignada, Solapada, UnidadInvalida, PersonaInvalida, RangoInvalido, DatosInvalidos }

public enum ResultadoCierreJefatura { Cerrada, Anulada, NoExiste, RangoInvalido, Solapada }

public interface IJefaturaUnidadRepositorio
{
    Task<JefaturaUnidad?> VigenteAsync(long inst, long unidadId, DateOnly fecha, CancellationToken ct);
    Task<IReadOnlyList<JefaturaUnidad>> HistoriaAsync(long inst, long unidadId, CancellationToken ct);
    Task<ResultadoJefatura> AsignarAsync(long inst, long usuarioId, long unidadId, long personaId, DateOnly desde, DateOnly? hasta, string? obs, CancellationToken ct);
    /// <summary>
    /// Fija VigenciaHasta. Si hasta &lt;= desde: una jefatura que aun no empieza se anula (se borra la fila, nunca estuvo vigente);
    /// una que ya empezo es RangoInvalido. Un hasta que choque con otra jefatura es Solapada. NoExiste si no es de la institucion.
    /// </summary>
    Task<ResultadoCierreJefatura> CerrarAsync(long inst, long usuarioId, long id, DateOnly hasta, CancellationToken ct);
}
