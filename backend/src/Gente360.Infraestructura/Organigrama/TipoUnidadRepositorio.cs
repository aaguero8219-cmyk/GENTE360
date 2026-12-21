using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Organigrama;

public sealed class TipoUnidadRepositorio(Gente360DbContext db) : ITipoUnidadRepositorio
{
    // Filtro explicito por institucion (ademas de RLS).
    public async Task<IReadOnlyList<TipoUnidad>> ListarAsync(long inst, CancellationToken ct) =>
        await db.TiposUnidad.AsNoTracking().Where(t => t.InstitucionId == inst)
            .OrderBy(t => t.Orden).ThenBy(t => t.Codigo).ToListAsync(ct);

    public Task<TipoUnidad?> ObtenerAsync(long inst, long id, CancellationToken ct) =>
        db.TiposUnidad.AsNoTracking().FirstOrDefaultAsync(t => t.InstitucionId == inst && t.Id == id, ct);
}
