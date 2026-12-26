using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas;

/// <summary>
/// Lectura de parametros nacionales APROBADOS. La tabla es nacional (politica lectura_general): funciona igual en una
/// sesion de institucion que en la de plataforma. Solo lectura, sin seguimiento de cambios.
/// </summary>
public sealed class ParametrosLegales(PlanillasDbContext db) : IParametrosLegales
{
    public async Task<ParametroVigente?> VigenteAsync(string codigo, DateOnly fecha, CancellationToken ct)
    {
        // [desde, hasta): el dia "hasta" ya pertenece a la vigencia siguiente. La exclusion garantiza a lo sumo una fila.
        var p = await db.ParametrosNacionales.AsNoTracking()
            .Where(x => x.Codigo == codigo && x.Estado == EstadoPropuesta.Aprobado
                && x.VigenteDesde <= fecha && (x.VigenteHasta == null || fecha < x.VigenteHasta))
            .OrderByDescending(x => x.VigenteDesde)
            .FirstOrDefaultAsync(ct);
        return p is null
            ? null
            : new ParametroVigente(p.Id, p.Codigo, p.Tipo, ValorParametro.Leer(p.Tipo, p.ValorJson), p.VigenteDesde, p.VigenteHasta, p.Norma);
    }
}
