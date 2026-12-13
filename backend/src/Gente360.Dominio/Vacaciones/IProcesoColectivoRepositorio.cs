namespace Gente360.Dominio.Vacaciones;

public interface IProcesoColectivoRepositorio
{
    /// <summary>Crea el proceso en Borrador con sus tramos y la seleccion de funcionarios, con bitacora, en una transaccion.</summary>
    Task<long> CrearAsync(ProcesoColectivoVacaciones p, IReadOnlyList<long> personaIds, long usuarioId, CancellationToken ct = default);
    /// <summary>Proceso con tramos y participantes (tracked).</summary>
    Task<ProcesoColectivoVacaciones?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    /// <summary>Procesos con tramos y participantes, mas recientes primero.</summary>
    Task<IReadOnlyList<ProcesoColectivoVacaciones>> ListarAsync(long inst, CancellationToken ct = default);
    /// <summary>Reclama atomicamente el paso Borrador -&gt; Solicitado (false si otro ya lo tomo o no estaba en Borrador).</summary>
    Task<bool> ReclamarSolicitadoAsync(long inst, long id, CancellationToken ct = default);
    /// <summary>Devuelve a Borrador un proceso Solicitado (sin boletas generadas, o ante un fallo).</summary>
    Task LiberarBorradorAsync(long inst, long id, CancellationToken ct = default);
    /// <summary>Persiste los motivos de exclusion (participantes ya modificados, tracked) y registra la bitacora del proceso.</summary>
    Task GuardarSolicitudAsync(ProcesoColectivoVacaciones p, int generadas, int excluidos, long usuarioId, CancellationToken ct = default);
    /// <summary>Boletas del proceso, por persona.</summary>
    Task<IReadOnlyList<SolicitudVacaciones>> BoletasAsync(long inst, long procesoId, CancellationToken ct = default);
    /// <summary>
    /// Resuelve en BLOQUE, en una transaccion: Solicitado -&gt; Aprobado (boletas Solicitada pasan a Aprobada) o
    /// Solicitado -&gt; Rechazado (boletas a Rechazada y sus movimientos de consumo se anulan). False si el proceso ya no estaba Solicitado.
    /// </summary>
    Task<bool> ResolverEnBloqueAsync(long inst, long id, bool aprobar, string? observacion, long usuarioId, CancellationToken ct = default);
}
