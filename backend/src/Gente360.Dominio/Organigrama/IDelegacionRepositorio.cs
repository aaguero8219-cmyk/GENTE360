namespace Gente360.Dominio.Organigrama;

public enum ResultadoDelegacion { Creada, AutoDelegacion, RangoInvalido, SolapeTotal, PersonaInvalida, TramiteInvalido, DatosInvalidos }

public interface IDelegacionRepositorio
{
    /// <summary>Delegaciones del delegante vigentes en la fecha (desde &lt;= fecha &lt; hasta).</summary>
    Task<IReadOnlyList<DelegacionAprobacion>> VigentesDeDeleganteAsync(long inst, long deleganteId, DateOnly fecha, CancellationToken ct);
    /// <summary>Todas las de la institucion; con personaId, las que tiene como delegante o como suplente.</summary>
    Task<IReadOnlyList<DelegacionAprobacion>> ListarAsync(long inst, long? personaId, CancellationToken ct);
    /// <summary>Valida auto-delegacion, rango, personas de la institucion y solape (mismo delegante + mismo alcance/tipo de tramite).</summary>
    Task<ResultadoDelegacion> CrearAsync(DelegacionAprobacion d, long usuarioId, CancellationToken ct);
    Task<bool> EliminarAsync(long inst, long usuarioId, long id, CancellationToken ct);
}
