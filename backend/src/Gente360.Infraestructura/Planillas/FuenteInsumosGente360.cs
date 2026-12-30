using Gente360.Dominio.Planillas.Insumos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas;

/// <summary>
/// Insumos de Gente 360 para planilla (Inc 33): solo lectura del contexto general, sin transaccion. Un nombramiento rige en
/// [VigenciaDesde, VigenciaHasta). El monto de la plaza a la fecha es el del ultimo movimiento con monto y Fecha &lt;= fecha; si la plaza
/// no tiene movimientos a esa fecha, el de la plaza misma (R2). Nunca se edita nada de Gente 360. No lee pluses de la plaza (R3).
/// </summary>
public sealed class FuenteInsumosGente360(Gente360DbContext db) : IFuenteInsumos
{
    public Task<IReadOnlyList<NombramientoInsumo>> NombramientosVigentesAsync(long inst, DateOnly fecha, CancellationToken ct) =>
        Cargar(inst, fecha, fecha, ct);

    public Task<IReadOnlyList<NombramientoInsumo>> NombramientosEnRangoAsync(long inst, DateOnly desde, DateOnly hasta, CancellationToken ct) =>
        Cargar(inst, desde, hasta, ct);

    /// <summary>Nombramientos que tocan [desde, hasta]: VigenciaDesde &lt;= hasta y (sin fin o VigenciaHasta &gt; desde). Con desde = hasta es "vigente a la fecha".</summary>
    private async Task<IReadOnlyList<NombramientoInsumo>> Cargar(long inst, DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var fecha = hasta;
        var filas = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.VigenciaDesde <= hasta && (n.VigenciaHasta == null || n.VigenciaHasta > desde))
            .Join(db.Personas.AsNoTracking().Where(p => p.InstitucionId == inst), n => n.PersonaId, p => p.Id,
                (n, p) => new { n, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.NumeroIdentificacion })
            .ToListAsync(ct);
        if (filas.Count == 0) return [];

        var plazaIds = filas.Where(x => x.n.PlazaId != null).Select(x => x.n.PlazaId!.Value).Distinct().ToList();
        var plazas = await db.Plazas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && plazaIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Numero, p.CategoriaSalarialId, p.MontoBase })
            .ToDictionaryAsync(p => p.Id, ct);
        var movimientos = (await db.MovimientosPlaza.AsNoTracking()
                .Where(m => m.InstitucionId == inst && plazaIds.Contains(m.PlazaId) && m.Fecha <= fecha && m.MontoBase != null)
                .Select(m => new { m.PlazaId, m.Fecha, m.Id, m.MontoBase })
                .ToListAsync(ct))
            .GroupBy(m => m.PlazaId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.Fecha).ThenByDescending(m => m.Id).First().MontoBase);
        var categoriaIds = plazas.Values.Where(p => p.CategoriaSalarialId != null).Select(p => p.CategoriaSalarialId!.Value).Distinct().ToList();
        var tipos = await db.CategoriasSalariales.AsNoTracking()
            .Where(c => c.InstitucionId == inst && categoriaIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Tipo, ct);

        return filas
            .Select(x =>
            {
                var plaza = x.n.PlazaId is { } pid ? plazas.GetValueOrDefault(pid) : null;
                var conHistorial = plaza is not null && movimientos.ContainsKey(plaza.Id);
                var monto = plaza is null ? null : conHistorial ? movimientos[plaza.Id] : plaza.MontoBase;
                var categoria = plaza?.CategoriaSalarialId;
                var nombre = string.Join(' ', new[] { x.Nombre, x.PrimerApellido, x.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
                return new NombramientoInsumo(x.n.PersonaId, nombre, x.NumeroIdentificacion, x.n.Id, x.n.Puesto, plaza?.Id, plaza?.Numero,
                    categoria, categoria is { } c && tipos.TryGetValue(c, out var t) ? t : null, monto, conHistorial, x.n.JornadaId,
                    x.n.VigenciaDesde, x.n.VigenciaHasta);
            })
            .OrderBy(x => x.Nombre, StringComparer.Ordinal).ThenBy(x => x.NombramientoId)
            .ToList();
    }
}
