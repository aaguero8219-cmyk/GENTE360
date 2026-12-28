using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas;

/// <summary>
/// Lectura de parametros APROBADOS. La tabla nacional tiene politica lectura_general (funciona en sesion de institucion
/// y de plataforma); la institucional, aislamiento_institucion y ademas filtro explicito por institucion. Solo lectura,
/// sin seguimiento ni transacciones: consultas secuenciales sobre el mismo contexto (una conexion a la vez).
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

    public async Task<ParametroAplicable?> VigenteParaAsync(long institucionId, string codigo, DateOnly fecha, CancellationToken ct)
    {
        var e = await db.ParametrosInstitucion.AsNoTracking()
            .Where(x => x.InstitucionId == institucionId && x.Codigo == codigo && x.Estado == EstadoPropuesta.Aprobado
                && x.VigenteDesde <= fecha && (x.VigenteHasta == null || fecha < x.VigenteHasta))
            .OrderByDescending(x => x.VigenteDesde)
            .FirstOrDefaultAsync(ct);
        if (e is not null)
        {
            var nacionales = await NacionalesAprobadosAsync(db, [codigo], ct);
            var vigente = new ParametroVigente(e.Id, e.Codigo, e.Tipo, ValorParametro.Leer(e.Tipo, e.ValorJson), e.VigenteDesde,
                e.VigenteHasta, e.Norma);
            return new ParametroAplicable(OrigenParametro.Institucion, vigente,
                e.RequiereRevision(nacionales.GetValueOrDefault(codigo, [])));
        }

        var n = await VigenteAsync(codigo, fecha, ct);
        return n is null ? null : new ParametroAplicable(OrigenParametro.Nacional, n, false);
    }

    /// <summary>Vigencias nacionales APROBADAS (con su momento de aprobacion) de los codigos dados, para calcular la revision.</summary>
    public static async Task<Dictionary<string, List<(DateOnly Desde, DateOnly? Hasta, DateTimeOffset? AprobadoEn)>>> NacionalesAprobadosAsync(
        PlanillasDbContext db, IReadOnlyCollection<string> codigos, CancellationToken ct)
    {
        var filas = await db.ParametrosNacionales.AsNoTracking()
            .Where(x => codigos.Contains(x.Codigo) && x.Estado == EstadoPropuesta.Aprobado)
            .Select(x => new { x.Codigo, x.VigenteDesde, x.VigenteHasta, x.ResueltoEn })
            .ToListAsync(ct);
        return filas.GroupBy(x => x.Codigo, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => (x.VigenteDesde, x.VigenteHasta, x.ResueltoEn)).ToList(), StringComparer.Ordinal);
    }
}
