using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Regla del salario global (Inc 33.2, ruling T3): un plus cuyo concepto no admite el salario global no rige junto a un esquema
/// Global. Se evalua en los DOS ordenes: al proponer y aprobar el componente (perfiles Global aprobados pasados, vigentes o
/// futuros que se traslapen) y al aprobar un perfil Global (componentes aprobados que sigan vigentes en su inicio). La version
/// del concepto se toma en max(inicio del componente, inicio del perfil); sin version vigente no se marca.
/// </summary>
public static class ReglaSalarioGlobal
{
    /// <summary>
    /// Serializa, por persona, la aprobacion de componentes y perfiles Global: sin esto dos aprobaciones simultaneas (una en
    /// cada tabla) no se verian entre si. Solo dentro de una transaccion abierta (se libera al terminarla).
    /// </summary>
    public static Task BloquearPersonaAsync(PlanillasDbContext db, long inst, long personaId, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('planilla.salario_global:' || {0}::text || ':' || {1}::text, 0))",
            [inst, personaId], ct);

    /// <summary>
    /// True si algun perfil Global aprobado de la persona se traslapa con [desde, hasta) y el concepto vigente en
    /// max(inicio del componente, inicio del perfil) no admite el salario global.
    /// </summary>
    public static async Task<bool> ChocaConGlobalAsync(PlanillasDbContext db, long inst, long personaId, long conceptoId, DateOnly desde,
        DateOnly? hasta, CancellationToken ct)
    {
        var perfiles = await db.PerfilesPago.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId && x.Estado == EstadoPropuesta.Aprobado && x.Esquema == EsquemaSalarial.Global
                && (x.VigenteHasta == null || x.VigenteHasta > desde) && (hasta == null || x.VigenteDesde < hasta))
            .ToListAsync(ct);
        if (perfiles.Count == 0) return false;
        var versiones = await VersionesAprobadasAsync(db, inst, [conceptoId], ct);
        return perfiles.Any(p => Excluido(versiones, conceptoId, p.VigenteDesde > desde ? p.VigenteDesde : desde));
    }

    /// <summary>
    /// True si la persona tiene componentes aprobados que siguen vigentes en <paramref name="desde"/> (inicio de un perfil Global
    /// abierto) y cuyo concepto no admite el salario global.
    /// </summary>
    public static async Task<bool> HayComponentesExcluidosAsync(PlanillasDbContext db, long inst, long personaId, DateOnly desde, CancellationToken ct)
    {
        var vigentes = await db.ComponentesPersona.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.PersonaId == personaId && c.Estado == EstadoPropuesta.Aprobado
                && (c.VigenteHasta == null || c.VigenteHasta > desde))
            .Join(db.Pluses.AsNoTracking().Where(p => p.InstitucionId == inst && p.ConceptoId != null),
                c => c.PlusId, p => p.Id, (c, p) => new { c.VigenteDesde, Concepto = p.ConceptoId!.Value })
            .ToListAsync(ct);
        if (vigentes.Count == 0) return false;
        var versiones = await VersionesAprobadasAsync(db, inst, vigentes.Select(v => v.Concepto).Distinct().ToList(), ct);
        return vigentes.Any(v => Excluido(versiones, v.Concepto, v.VigenteDesde > desde ? v.VigenteDesde : desde));
    }

    private static Task<List<ConceptoVersion>> VersionesAprobadasAsync(PlanillasDbContext db, long inst, IReadOnlyCollection<long> conceptos, CancellationToken ct) =>
        db.ConceptoVersiones.AsNoTracking()
            .Where(v => v.InstitucionId == inst && conceptos.Contains(v.ConceptoId) && v.Estado == EstadoPropuesta.Aprobado).ToListAsync(ct);

    /// <summary>La version aprobada que rige en la fecha tiene PermiteSalarioGlobal = false.</summary>
    private static bool Excluido(List<ConceptoVersion> versiones, long conceptoId, DateOnly fecha) =>
        ConceptoVersion.VigenteEn(versiones.Where(v => v.ConceptoId == conceptoId), fecha) is { PermiteSalarioGlobal: false };
}
