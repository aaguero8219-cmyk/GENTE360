using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Infraestructura.AccionesPersonal;

/// <summary>STUB de T1: la implementacion real (CRUD + pasos + bitacora) llega en T2.</summary>
public sealed class TipoAprobacionRepositorio(Gente360DbContext db) : ITipoAprobacionRepositorio
{
    private readonly Gente360DbContext _db = db;
    public Task<IReadOnlyList<TipoAprobacion>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default) => throw new NotImplementedException("T2");
    public Task<(TipoAprobacion Tipo, IReadOnlyList<PasoAprobacionTipo> Pasos)?> ObtenerAsync(long inst, long id, CancellationToken ct = default) => throw new NotImplementedException("T2");
    public Task<long> CrearAsync(TipoAprobacion tipo, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T2");
    public Task ActualizarAsync(TipoAprobacion tipo, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T2");
    public Task ReemplazarPasosAsync(long inst, long tipoId, IReadOnlyList<(int Orden, long PersonaId)> pasos, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T2");
}
