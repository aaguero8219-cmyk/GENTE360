using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Lectura minima de ids del catalogo global <c>institucion</c> (sin institucion_id y sin RLS, por eso
/// no lleva filtro de tenant). La entidad no tiene bandera de activa: devuelve todas. Solo ids.
/// </summary>
public sealed class RepositorioInstituciones(Gente360DbContext db) : IRepositorioInstituciones
{
    public async Task<IReadOnlyList<long>> IdsActivasAsync(CancellationToken ct = default) =>
        await db.Instituciones.AsNoTracking().OrderBy(i => i.Id).Select(i => i.Id).ToListAsync(ct);
}
