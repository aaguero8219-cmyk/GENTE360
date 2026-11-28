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

    public async Task<string?> ValidarPadreAsync(long? unidadId, long? padreId, CancellationToken ct = default)
    {
        if (padreId is null) return null;
        var todas = await db.Unidades.ToListAsync(ct);
        if (todas.All(u => u.Id != padreId)) return "La unidad padre no existe.";
        if (unidadId is null) return null;
        if (padreId == unidadId) return "Una unidad no puede ser su propio padre.";
        var yo = todas.FirstOrDefault(u => u.Id == unidadId);
        if (yo is not null && yo.Descendientes().Any(d => d.Id == padreId))
            return "El padre propuesto es descendiente de la unidad (ciclo).";
        return null;
    }
}
