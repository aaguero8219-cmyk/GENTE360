using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Infraestructura.AccionesPersonal;

/// <summary>STUB de T1: Crear/consultas llegan en T3; Aprobar/Rechazar/Cancelar (transaccional) en T4.</summary>
public sealed class SolicitudAccionPersonalRepositorio(Gente360DbContext db) : ISolicitudAccionPersonalRepositorio
{
    private readonly Gente360DbContext _db = db;
    public Task<long> CrearAsync(SolicitudAccionPersonal solicitud, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T3");
    public Task<SolicitudAccionDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default) => throw new NotImplementedException("T3");
    public Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorProponenteAsync(long inst, long solicitadoPor, CancellationToken ct = default) => throw new NotImplementedException("T3");
    public Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorInstitucionAsync(long inst, EstadoSolicitudAccion? estado, CancellationToken ct = default) => throw new NotImplementedException("T3");
    public Task<IReadOnlyList<SolicitudAccionPersonal>> BandejaAsync(long inst, long personaAprobadoraId, int pagina, int tamano, CancellationToken ct = default) => throw new NotImplementedException("T3");
    public Task<ResultadoResolucionAccion> AprobarAsync(long inst, long id, long personaAprobadoraId, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T4");
    public Task<ResultadoResolucionAccion> RechazarAsync(long inst, long id, long personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default) => throw new NotImplementedException("T4");
    public Task<ResultadoResolucionAccion> CancelarAsync(long inst, long id, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T4");
}
