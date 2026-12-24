namespace Gente360.Dominio.Asistencia;

public enum ResultadoAsignacion { Ok, PersonaInexistente, JornadaInexistente, RangoInvalido, Solapada }

public enum ResultadoTerminar { Ok, NoEncontrada, RangoInvalido }

public interface IAsignacionJornadaRepositorio
{
    /// <summary>Asignacion vigente de la persona en la fecha; filtra por InstitucionId ademas de la RLS (doble barrera). Null si no hay.</summary>
    Task<AsignacionJornada?> VigenteAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default);

    /// <summary>Ids de las personas ACTIVAS con una asignacion de jornada vigente en la fecha (doble barrera por InstitucionId).</summary>
    Task<IReadOnlyList<long>> PersonasConJornadaAsync(long inst, DateOnly fecha, CancellationToken ct = default);

    /// <summary>Crea la asignacion; rechaza solapes de la misma persona (una sola vigente por dia).</summary>
    Task<(ResultadoAsignacion, AsignacionJornada?)> AsignarAsync(long inst, AsignacionJornada datos, CancellationToken ct = default);

    /// <summary>Cierra la asignacion abierta (sin fin) de la persona: VigenciaHasta = hasta (exclusivo); debe ser posterior al inicio.</summary>
    Task<(ResultadoTerminar, AsignacionJornada?)> TerminarAsync(long inst, long personaId, DateOnly hasta, CancellationToken ct = default);
}
