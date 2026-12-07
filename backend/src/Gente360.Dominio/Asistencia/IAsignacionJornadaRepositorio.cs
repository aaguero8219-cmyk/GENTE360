namespace Gente360.Dominio.Asistencia;

public enum ResultadoAsignacion { Ok, PersonaInexistente, JornadaInexistente, RangoInvalido, Solapada }

public interface IAsignacionJornadaRepositorio
{
    /// <summary>Asignacion vigente de la persona en la fecha (la RLS acota a la institucion del contexto); null si no hay.</summary>
    Task<AsignacionJornada?> VigenteAsync(long personaId, DateOnly fecha, CancellationToken ct = default);

    /// <summary>Crea la asignacion; rechaza solapes de la misma persona (una sola vigente por dia).</summary>
    Task<(ResultadoAsignacion, AsignacionJornada?)> AsignarAsync(long inst, AsignacionJornada datos, CancellationToken ct = default);
}
