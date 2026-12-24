using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

public sealed class SitioTrabajoRepositorio(Gente360DbContext db) : ISitioTrabajoRepositorio
{
    // Doble barrera: filtra por InstitucionId ademas de la RLS.
    public async Task<IReadOnlyList<SitioTrabajo>> ListarAsync(long inst, CancellationToken ct = default) =>
        await db.SitiosTrabajo.AsNoTracking().Where(s => s.InstitucionId == inst).OrderBy(s => s.Nombre).ToListAsync(ct);

    public Task<SitioTrabajo?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.SitiosTrabajo.AsNoTracking().FirstOrDefaultAsync(s => s.InstitucionId == inst && s.Id == id, ct);

    public async Task<SitioTrabajo> CrearAsync(long inst, SitioTrabajo s, CancellationToken ct = default)
    {
        s.InstitucionId = inst;
        db.SitiosTrabajo.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    public async Task<bool> ActualizarAsync(long inst, long id, string nombre, double lat, double lng, int radio, bool activo, CancellationToken ct = default)
    {
        var s = await db.SitiosTrabajo.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (s is null) return false;
        s.Nombre = nombre; s.Latitud = lat; s.Longitud = lng; s.RadioMetros = radio; s.Activo = activo;
        await db.SaveChangesAsync(ct);
        return true;
    }
}
