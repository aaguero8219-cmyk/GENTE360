using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

public sealed class MotivoAsistenciaRepositorio(Gente360DbContext db) : IMotivoAsistenciaRepositorio
{
    // Doble barrera: filtra por InstitucionId ademas de la RLS.
    public async Task<IReadOnlyList<MotivoAsistencia>> ListarAsync(long inst, CancellationToken ct = default) =>
        await db.MotivosAsistencia.AsNoTracking().Where(m => m.InstitucionId == inst).OrderBy(m => m.Nombre).ToListAsync(ct);

    public Task<MotivoAsistencia?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.MotivosAsistencia.AsNoTracking().FirstOrDefaultAsync(m => m.InstitucionId == inst && m.Id == id, ct);

    public async Task<MotivoAsistencia> CrearAsync(long inst, MotivoAsistencia m, CancellationToken ct = default)
    {
        m.InstitucionId = inst;
        db.MotivosAsistencia.Add(m);
        await db.SaveChangesAsync(ct);
        return m;
    }

    public async Task<bool> ActualizarAsync(long inst, long id, string nombre, string aplicaA, bool activo, CancellationToken ct = default)
    {
        var m = await db.MotivosAsistencia.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (m is null) return false;
        m.Nombre = nombre; m.AplicaA = aplicaA; m.Activo = activo;
        await db.SaveChangesAsync(ct);
        return true;
    }
}
