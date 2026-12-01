using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Infraestructura.AccionesPersonal;

/// <summary>STUB de T1: la implementacion real (CRUD + bitacora) llega en T2.</summary>
public sealed class TipoAccionPersonalRepositorio(Gente360DbContext db) : ITipoAccionPersonalRepositorio
{
    private readonly Gente360DbContext _db = db;
    public Task<IReadOnlyList<TipoAccionPersonal>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default) => throw new NotImplementedException("T2");
    public Task<TipoAccionPersonal?> ObtenerAsync(long inst, long id, CancellationToken ct = default) => throw new NotImplementedException("T2");
    public Task<long> CrearAsync(TipoAccionPersonal tipo, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T2");
    public Task ActualizarAsync(TipoAccionPersonal tipo, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T2");
}
