using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas.Escala;

/// <summary>
/// Lectura de la escala salarial aprobada (Inc 32): el monto vigente de una categoria a una fecha sale de la ultima escala
/// <c>Aprobada</c> cuya fecha de aplicacion ya se alcanzo. Las lineas retiradas (<c>RetiradaEn</c>) no son parte de la escala.
/// </summary>
public sealed class EscalaSalarialAprobada(PlanillasDbContext db) : IEscalaSalarial, IEscalasAprobadas, ILineasEscala
{
    public async Task<MontoEscala?> MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct)
    {
        var escala = await VigenteAsync(db, inst, fecha, ct);
        if (escala is null) return null;
        var l = await db.LineasEscalaSalarial.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.EscalaId == escala.Id && x.CategoriaSalarialId == categoriaSalarialId && x.RetiradaEn == null, ct);
        if (l is null) return null;
        var monto = l.Tipo == TipoCategoriaSalarial.Global ? l.MontoGlobal : l.MontoBase;
        return monto is null ? null : new MontoEscala(monto.Value, l.Tipo, escala.FechaAplicacion!.Value);
    }

    public Task<bool> HayAlgunaAsync(long inst, CancellationToken ct) =>
        db.EscalasSalariales.AsNoTracking().AnyAsync(e => e.InstitucionId == inst && e.Estado == EstadoEscala.Aprobada, ct);

    public async Task<LineaEscalaMontos?> VigenteAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct)
    {
        var escala = await VigenteAsync(db, inst, fecha, ct);
        return escala is null ? null : await LineaAsync(inst, escala, categoriaSalarialId, ct);
    }

    public async Task<LineaEscalaMontos?> DeEscalaAsync(long inst, long escalaId, long categoriaSalarialId, CancellationToken ct)
    {
        var escala = await db.EscalasSalariales.AsNoTracking()
            .FirstOrDefaultAsync(e => e.InstitucionId == inst && e.Id == escalaId && e.Estado == EstadoEscala.Aprobada && e.FechaAplicacion != null, ct);
        return escala is null ? null : await LineaAsync(inst, escala, categoriaSalarialId, ct);
    }

    public Task<DateOnly?> PrimeraAplicacionAsync(long inst, CancellationToken ct) =>
        db.EscalasSalariales.AsNoTracking()
            .Where(e => e.InstitucionId == inst && e.Estado == EstadoEscala.Aprobada && e.FechaAplicacion != null)
            .MinAsync(e => e.FechaAplicacion, ct);

    private async Task<LineaEscalaMontos?> LineaAsync(long inst, EscalaSalarial escala, long categoriaSalarialId, CancellationToken ct)
    {
        var l = await db.LineasEscalaSalarial.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.EscalaId == escala.Id && x.CategoriaSalarialId == categoriaSalarialId && x.RetiradaEn == null, ct);
        return l is null ? null : new LineaEscalaMontos(escala.Id, escala.Numero, escala.FechaAplicacion!.Value, escala.AplicaSalarioGlobal, l.Tipo, l.MontoBase, l.MontoGlobal);
    }

    /// <summary>Escala aprobada con la mayor fecha de aplicacion alcanzada a <paramref name="fecha"/> (null si no hay).</summary>
    internal static Task<EscalaSalarial?> VigenteAsync(PlanillasDbContext db, long inst, DateOnly fecha, CancellationToken ct) =>
        db.EscalasSalariales.AsNoTracking()
            .Where(e => e.InstitucionId == inst && e.Estado == EstadoEscala.Aprobada && e.FechaAplicacion != null && e.FechaAplicacion <= fecha)
            .OrderByDescending(e => e.FechaAplicacion)
            .FirstOrDefaultAsync(ct);
}
