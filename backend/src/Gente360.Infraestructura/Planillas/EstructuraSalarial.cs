using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas;

/// <summary>
/// Estructura salarial legal de un puesto a una fecha (Inc 34). Solo lectura. La base sale unicamente de <see cref="IEscalaSalarial"/>.
/// "En la fecha F" se mide con la fecha de Costa Rica (UTC-6) de las marcas de tiempo. Lecturas en bloque y de una conexion a la vez:
/// primero Gente360DbContext (plaza, clase, categoria), luego la escala, luego PlanillasDbContext.
/// </summary>
public sealed class EstructuraSalarial(Gente360DbContext general, PlanillasDbContext planillas, IEscalaSalarial escala) : IEstructuraSalarial
{
    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);

    private static DateOnly FechaCR(DateTimeOffset t) => DateOnly.FromDateTime(t.UtcDateTime.Add(OffsetCR));

    public async Task<ResultadoPlusPuesto?> PlusDelPuestoAsync(long inst, long plazaId, long plusId, DateOnly fecha, CancellationToken ct)
    {
        var e = await PuestoAsync(inst, plazaId, fecha, ct);
        return e.Pluses.FirstOrDefault(p => p.PlusId == plusId)?.Resultado;
    }

    public async Task<EstructuraPuesto> PuestoAsync(long inst, long plazaId, DateOnly fecha, CancellationToken ct) =>
        (await PuestosAsync(inst, [plazaId], fecha, ct))[plazaId];

    public async Task<IReadOnlyDictionary<long, EstructuraPuesto>> PuestosAsync(long inst, IReadOnlyCollection<long> plazaIds, DateOnly fecha, CancellationToken ct)
    {
        var ids = plazaIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<long, EstructuraPuesto>();

        // 1) Gente360DbContext: plazas, clases y categorias.
        var plazas = await general.Plazas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && ids.Contains(p.Id))
            .Select(p => new { p.Id, p.CategoriaSalarialId, p.ClaseDePuestoId })
            .ToDictionaryAsync(p => p.Id, ct);
        var claseIds = plazas.Values.Where(p => p.CategoriaSalarialId == null && p.ClaseDePuestoId != null)
            .Select(p => p.ClaseDePuestoId!.Value).Distinct().ToList();
        var clases = claseIds.Count == 0
            ? new Dictionary<long, long?>()
            : await general.ClasesPuesto.AsNoTracking()
                .Where(c => c.InstitucionId == inst && claseIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.CategoriaSalarialId, ct);
        var categoriaDe = ids.ToDictionary(id => id, id =>
        {
            if (!plazas.TryGetValue(id, out var p)) return (long?)null;
            if (p.CategoriaSalarialId is { } c) return c;
            return p.ClaseDePuestoId is { } cl && clases.TryGetValue(cl, out var cc) ? cc : null;
        });
        var categoriaIds = categoriaDe.Values.Where(c => c != null).Select(c => c!.Value).Distinct().ToList();
        var tipos = categoriaIds.Count == 0
            ? new Dictionary<long, TipoCategoriaSalarial>()
            : await general.CategoriasSalariales.AsNoTracking()
                .Where(c => c.InstitucionId == inst && categoriaIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Tipo, ct);

        // 2) La escala: una llamada por categoria distinta.
        var escalas = new Dictionary<long, MontoEscala?>();
        foreach (var c in categoriaIds.Where(tipos.ContainsKey))
            escalas[c] = await escala.MontoAprobadoAsync(inst, c, fecha, ct);

        // 3) PlanillasDbContext: asignaciones, pluses, columnas y valores.
        var finDia = new DateTimeOffset(fecha.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).Add(-OffsetCR); // inicio del dia siguiente en CR, en UTC
        var asignaciones = (await planillas.PlusesPuesto.AsNoTracking()
                .Where(a => a.InstitucionId == inst && ids.Contains(a.PlazaId) && a.AsignadoEn < finDia && (a.RetiradoEn == null || a.RetiradoEn >= finDia))
                .ToListAsync(ct))
            .GroupBy(a => (a.PlazaId, a.PlusId))
            .Select(g => g.OrderByDescending(a => a.Id).First())
            .ToList();
        var plusIds = asignaciones.Select(a => a.PlusId).Distinct().ToList();
        var pluses = plusIds.Count == 0
            ? new Dictionary<long, PlusSalarial>()
            : await planillas.Pluses.AsNoTracking().Where(p => p.InstitucionId == inst && plusIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var columnas = plusIds.Count == 0
            ? new Dictionary<long, List<ColumnaEstructuraPlus>>()
            : (await planillas.ColumnasEstructuraPlus.AsNoTracking()
                    .Where(c => c.InstitucionId == inst && plusIds.Contains(c.PlusId) && (c.RetiradaEn == null || c.RetiradaEn >= finDia))
                    .ToListAsync(ct))
                .GroupBy(c => c.PlusId)
                .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Orden).ThenBy(c => c.Id).ToList());
        var asignacionIds = asignaciones.Select(a => a.Id).ToList();
        var valores = asignacionIds.Count == 0
            ? new Dictionary<(long, long), ValorPlusPuesto>()
            : (await planillas.ValoresPlusPuesto.AsNoTracking()
                    .Where(v => v.InstitucionId == inst && asignacionIds.Contains(v.PlusPuestoId)
                        && v.VigenteDesde <= fecha && (v.VigenteHasta == null || fecha < v.VigenteHasta))
                    .ToListAsync(ct))
                .GroupBy(v => (v.PlusPuestoId, v.ColumnaId))
                .ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.Id).First());

        var resultado = new Dictionary<long, EstructuraPuesto>();
        foreach (var id in ids)
        {
            BasePuesto b;
            if (categoriaDe[id] is not { } cat || !tipos.TryGetValue(cat, out var tipo))
                b = new BasePuesto(EstadoBase.SinCategoria, null, null, null);
            else if (escalas[cat] is { } m)
                b = new BasePuesto(EstadoBase.Disponible, cat, Mapear(m.Tipo), m.Monto);
            else
                b = new BasePuesto(EstadoBase.SinEscala, cat, Mapear(tipo), null);

            var lista = new List<PlusDelPuesto>();
            foreach (var a in asignaciones.Where(a => a.PlazaId == id))
            {
                if (!pluses.TryGetValue(a.PlusId, out var plus)) continue;
                var cols = (columnas.GetValueOrDefault(a.PlusId) ?? [])
                    .Select(c =>
                    {
                        var v = valores.GetValueOrDefault((a.Id, c.Id));
                        return new ColumnaDelPlus(c.Id, c.Nombre, c.TipoDato, c.Orden,
                            v is null ? null : new ValorVigente(v.Id, v.Modo, v.ValorNumero, v.ValorTexto, v.VigenteDesde, v.VigenteHasta));
                    }).ToList();
                var paraCalculo = cols.Where(c => c.Valor != null).Select(c => new ValorColumna(c.TipoDato, c.Valor!.Modo, c.Valor.Numero)).ToList();
                var r = CalculadorPlusPuesto.Calcular(plus.Tipo, paraCalculo, b.Monto, b.Esquema);
                lista.Add(new PlusDelPuesto(a.Id, plus.Id, plus.Codigo, plus.Descripcion, plus.Tipo, FechaCR(a.AsignadoEn), cols, r));
            }
            lista = [.. lista.OrderBy(p => p.Codigo, StringComparer.Ordinal).ThenBy(p => p.PlusPuestoId)];

            decimal? total = null;
            if (b.Monto is { } baseMonto)
                total = b.Esquema == EsquemaSalarial.Global
                    ? baseMonto
                    : baseMonto + lista.Where(p => p.Resultado.Estado == EstadoPlusPuesto.Calculado).Sum(p => p.Resultado.MontoFijo ?? 0m);
            resultado[id] = new EstructuraPuesto(id, b, lista, total);
        }
        return resultado;
    }

    private static EsquemaSalarial Mapear(TipoCategoriaSalarial t) => t == TipoCategoriaSalarial.Global ? EsquemaSalarial.Global : EsquemaSalarial.Compuesto;
}
