using Gente360.Dominio.Catalogos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Catalogos;

public sealed class CatalogoRepositorio(Gente360DbContext db) : ICatalogoRepositorio
{
    public async Task<IReadOnlyList<Unidad>?> DescendientesAsync(long unidadId, CancellationToken ct = default)
    {
        // RLS limita a la institucion actual; el seguimiento de cambios enlaza Padre/Hijos (fix-up).
        var todas = await db.Unidades.ToListAsync(ct);
        return todas.FirstOrDefault(u => u.Id == unidadId)?.Descendientes();
    }

    // Filtro explicito por institucion (ademas de RLS); AsNoTracking: el arbol se enlaza en memoria en el servicio.
    public async Task<IReadOnlyList<Unidad>> ListarAsync(long inst, CancellationToken ct = default) =>
        await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst).ToListAsync(ct);

    public async Task<string?> ValidarPadreAsync(long? unidadId, long? padreId, CancellationToken ct = default)
    {
        if (padreId is null) return null;
        var todas = await db.Unidades.ToListAsync(ct);
        var padre = todas.FirstOrDefault(u => u.Id == padreId);
        if (padre is null) return "La unidad padre no existe.";
        var yo = unidadId is null ? null : todas.FirstOrDefault(u => u.Id == unidadId);
        // Reparentar (o crear) bajo una unidad inactiva se rechaza; conservar el padre actual es valido.
        if (!padre.Activo && yo?.PadreId != padreId) return "La unidad padre est\u00e1 inactiva.";
        if (unidadId is null) return null;
        if (padreId == unidadId) return "Una unidad no puede ser su propio padre.";
        if (yo is not null && yo.Descendientes().Any(d => d.Id == padreId))
            return "El padre propuesto es descendiente de la unidad (ciclo).";
        return null;
    }
}
