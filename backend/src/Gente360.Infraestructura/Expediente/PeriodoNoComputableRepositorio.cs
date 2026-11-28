using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

public sealed class PeriodoNoComputableRepositorio(Gente360DbContext db) : IPeriodoNoComputableRepositorio
{
    public async Task<IReadOnlyList<PeriodoNoComputable>> ListarAsync(long institucionId, long personaId, CancellationToken ct = default) =>
        await db.PeriodosNoComputables.AsNoTracking()
            .Where(p => p.InstitucionId == institucionId && p.PersonaId == personaId)
            .OrderBy(p => p.Desde).ThenBy(p => p.Id).ToListAsync(ct);
}
