using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>
/// UNICA fuente de la proporcion de jornada de un nombramiento (Inc 27.1): la jornada catalogada del nombramiento o, si no la trae, la de su plaza.
/// null = sin jornada catalogada o con la proporcion sin confirmar; quien la usa no debe presumir tiempo completo.
/// </summary>
public static class ProporcionJornada
{
    public static async Task<decimal?> ResolverAsync(Gente360DbContext db, long inst, Nombramiento? n, CancellationToken ct)
    {
        if (n is null) return null;
        var jornadaId = n.JornadaId;
        if (jornadaId is null && n.PlazaId is { } pid)
            jornadaId = await db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst && p.Id == pid).Select(p => p.JornadaId).FirstOrDefaultAsync(ct);
        return jornadaId is { } j
            ? await db.Jornadas.AsNoTracking().Where(x => x.InstitucionId == inst && x.Id == j).Select(x => x.Proporcion).FirstOrDefaultAsync(ct)
            : null;
    }
}
