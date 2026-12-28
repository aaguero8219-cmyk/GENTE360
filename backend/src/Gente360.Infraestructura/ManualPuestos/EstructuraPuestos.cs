using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.ManualPuestos;

/// <summary>
/// Estructura organizacional de una clase (spec Inc 30 §6.1, §6.2, §6.6, §12). Estado y titular se calculan al corte a partir
/// de los nombramientos y las ausencias; nada se almacena. Carga todo en bloque (una consulta por tabla, sin N+1) y resuelve
/// plaza por plaza en memoria. La ausencia activa sigue la misma definición que <see cref="ReglaSustitucion"/>: la persona
/// ausente es quien tiene el nombramiento ordinario vigente al corte, <c>Desde &lt;= corte</c> y (<c>Hasta</c> nulo o
/// <c>corte &lt;= Hasta</c>), con <c>Hasta</c> = último día ausente (el reintegro guarda el día anterior al regreso). Toda
/// consulta filtra por institución además de la RLS.
/// </summary>
public sealed class EstructuraPuestos(Gente360DbContext db, PlanillasDbContext planillas) : IEstructuraPuestos
{
    public async Task<EstructuraClase?> PorClaseAsync(long inst, long claseId, DateOnly corte, CancellationToken ct = default)
    {
        var clase = await db.ClasesPuesto.AsNoTracking().FirstOrDefaultAsync(c => c.Id == claseId && c.InstitucionId == inst, ct);
        if (clase is null) return null;
        var plazas = await db.Plazas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.ClaseDePuestoId == claseId && p.Estado != EstadoPlaza.Eliminada)
            .OrderBy(p => p.Numero).ThenBy(p => p.Id)
            .ToListAsync(ct);
        var sinClase = await db.Plazas.AsNoTracking()
            .CountAsync(p => p.InstitucionId == inst && p.ClaseDePuestoId == null && p.Estado != EstadoPlaza.Eliminada, ct);
        return new EstructuraClase(await ConstruirAsync(inst, plazas, clase.Nombre, corte, ct), sinClase);
    }

    public async Task<PuestoFila?> PuestoAsync(long inst, long plazaId, DateOnly corte, CancellationToken ct = default)
    {
        var plaza = await db.Plazas.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == plazaId && p.InstitucionId == inst && p.ClaseDePuestoId != null && p.Estado != EstadoPlaza.Eliminada, ct);
        if (plaza is null) return null;
        var nombreClase = await db.ClasesPuesto.AsNoTracking()
            .Where(c => c.Id == plaza.ClaseDePuestoId && c.InstitucionId == inst).Select(c => c.Nombre).FirstOrDefaultAsync(ct);
        if (nombreClase is null) return null;
        return (await ConstruirAsync(inst, [plaza], nombreClase, corte, ct)).Single();
    }

    public async Task<IReadOnlyList<TitularHistorico>?> TitularesAsync(long inst, long plazaId, CancellationToken ct = default)
    {
        // El historial se conserva aunque la plaza se elimine; solo se exige que exista y tenga clase.
        if (!await db.Plazas.AsNoTracking().AnyAsync(p => p.Id == plazaId && p.InstitucionId == inst && p.ClaseDePuestoId != null, ct))
            return null;
        var noms = await (from n in db.Nombramientos.AsNoTracking()
                          join p in db.Personas.AsNoTracking() on n.PersonaId equals p.Id
                          where n.InstitucionId == inst && n.PlazaId == plazaId && p.InstitucionId == inst
                          orderby n.VigenciaDesde descending, n.Id descending
                          select new { n.Id, n.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, n.VigenciaDesde, n.VigenciaHasta,
                              n.NumeroAccionPersonal, n.EsSustitucion, n.Condicion })
            .ToListAsync(ct);
        var ids = noms.Select(n => (long?)n.Id).ToList();
        var solicitudes = (await (from s in db.SolicitudesAccionPersonal.AsNoTracking()
                                  join t in db.TiposAccionPersonal.AsNoTracking() on s.TipoAccionPersonalId equals t.Id into ts
                                  from t in ts.DefaultIfEmpty()
                                  where s.InstitucionId == inst && ids.Contains(s.NombramientoResultanteId)
                                  orderby s.Id
                                  select new { s.Id, Nombramiento = s.NombramientoResultanteId!.Value, Tipo = t == null ? null : t.Nombre, s.Justificacion })
            .ToListAsync(ct)).GroupBy(s => s.Nombramiento).ToDictionary(g => g.Key, g => g.First());

        return noms.Select(n =>
        {
            solicitudes.TryGetValue(n.Id, out var s);
            return new TitularHistorico(n.Id, new PersonaRef(n.PersonaId, NombreCompleto(n.Nombre, n.PrimerApellido, n.SegundoApellido)),
                n.VigenciaDesde, n.VigenciaHasta, n.NumeroAccionPersonal, n.EsSustitucion, n.Condicion.ToString(),
                s?.Id, s?.Tipo, s?.Justificacion);
        }).ToList();
    }

    /// <summary>Resuelve el estado de cada plaza al corte con cuatro lecturas en bloque (nombramientos, ausencias, personas, unidades).</summary>
    private async Task<List<PuestoFila>> ConstruirAsync(long inst, IReadOnlyList<Plaza> plazas, string nombreClase, DateOnly corte, CancellationToken ct)
    {
        var plazaIds = plazas.Select(p => (long?)p.Id).ToList();
        var vigentes = (await db.Nombramientos.AsNoTracking()
                .Where(n => n.InstitucionId == inst && plazaIds.Contains(n.PlazaId) && n.VigenciaDesde <= corte
                    && (n.VigenciaHasta == null || n.VigenciaHasta > corte))
                .Select(n => new { PlazaId = n.PlazaId!.Value, n.PersonaId, n.EsSustitucion, n.Condicion })
                .ToListAsync(ct))
            .ToLookup(n => n.PlazaId);
        var ausencias = (await db.AusenciasTitularPlaza.AsNoTracking()
                .Where(a => a.InstitucionId == inst && plazaIds.Contains(a.PlazaId) && a.Desde <= corte && (a.Hasta == null || corte <= a.Hasta))
                .ToListAsync(ct))
            .ToLookup(a => (a.PlazaId, a.PersonaId));

        var personaIds = vigentes.SelectMany(g => g).Select(n => n.PersonaId).Distinct().ToList();
        var personas = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && personaIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido })
            .ToDictionaryAsync(p => p.Id, p => new PersonaRef(p.Id, NombreCompleto(p.Nombre, p.PrimerApellido, p.SegundoApellido)), ct);

        var unidadIds = plazas.Where(p => p.UnidadId is not null).Select(p => p.UnidadId!.Value).Distinct().ToList();
        var unidades = await db.Unidades.AsNoTracking()
            .Where(u => u.InstitucionId == inst && unidadIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Nombre, u.PadreId })
            .ToDictionaryAsync(u => u.Id, ct);
        var padreIds = unidades.Values.Where(u => u.PadreId is not null).Select(u => u.PadreId!.Value).Distinct().ToList();
        var padres = await db.Unidades.AsNoTracking()
            .Where(u => u.InstitucionId == inst && padreIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);

        // Pluses vigentes (resolucion legal §6.5): una sola lectura para todas las plazas, solo identificacion del plus.
        var idsPlaza = plazas.Select(p => p.Id).ToList();
        var pluses = (await (from pp in planillas.PlusesPuesto.AsNoTracking()
                             join pl in planillas.Pluses.AsNoTracking() on new { Id = pp.PlusId, pp.InstitucionId } equals new { pl.Id, pl.InstitucionId }
                             where pp.InstitucionId == inst && idsPlaza.Contains(pp.PlazaId) && pp.RetiradoEn == null
                             orderby pl.Codigo
                             select new { pp.PlazaId, Ref = new PlusRef(pl.Id, pl.Codigo, pl.Descripcion) })
                .ToListAsync(ct))
            .ToLookup(x => x.PlazaId, x => x.Ref);

        var finalizados = (await db.ManualesPuestoEspecifico.AsNoTracking()
            .Where(m => m.InstitucionId == inst && m.Finalizado && idsPlaza.Contains(m.PlazaId)).Select(m => m.PlazaId).ToListAsync(ct)).ToHashSet();

        var filas = new List<PuestoFila>(plazas.Count);
        foreach (var plaza in plazas)
        {
            var delPuesto = vigentes[plaza.Id].ToList();
            var ordinario = delPuesto.FirstOrDefault(n => !n.EsSustitucion);
            var sustituto = delPuesto.FirstOrDefault(n => n.EsSustitucion);
            // Ausencia activa solo si la persona ausente aun tiene su nombramiento ordinario vigente (§12.1).
            var ausencia = ordinario is null ? null : ausencias[(plaza.Id, ordinario.PersonaId)].OrderByDescending(a => a.Desde).ThenByDescending(a => a.Id).FirstOrDefault();

            EstadoPuesto estado;
            PersonaRef? titular = null;
            string? condicion = null;
            if (sustituto is not null)
            {
                estado = EstadoPuesto.Interino;
                titular = personas.GetValueOrDefault(sustituto.PersonaId);
                condicion = sustituto.Condicion.ToString();
            }
            else if (ordinario is null) estado = EstadoPuesto.VacanteEnPropiedad;
            else if (ausencia is not null) estado = EstadoPuesto.VacanteInterina;
            else
            {
                estado = ordinario.Condicion == Condicion.Propiedad ? EstadoPuesto.Propiedad : EstadoPuesto.Interino;
                titular = personas.GetValueOrDefault(ordinario.PersonaId);
                condicion = ordinario.Condicion.ToString();
            }
            // Con ausencia activa, o con sustituto y ordinario vigente (§6.2 renglon 5), se indica quien es el propietario ausente.
            var propietarioAusente = ordinario is not null && (ausencia is not null || sustituto is not null)
                ? personas.GetValueOrDefault(ordinario.PersonaId) : null;

            unidades.TryGetValue(plaza.UnidadId ?? 0, out var unidad);
            long? dependenciaId = unidad?.PadreId;
            var dependencia = dependenciaId is { } d ? padres.GetValueOrDefault(d) : null;
            filas.Add(new PuestoFila(plaza.Id, $"{plaza.Numero} {nombreClase}", dependencia is null ? null : dependenciaId, dependencia,
                unidad is null ? null : plaza.UnidadId, unidad?.Nombre, estado, plaza.Estado == EstadoPlaza.Congelada, titular, condicion,
                propietarioAusente, ausencia is null ? null : new AusenciaVista(ausencia.Id, ausencia.Desde, ausencia.Hasta, ausencia.Motivo, ausencia.Observacion),
                pluses[plaza.Id].ToList(), finalizados.Contains(plaza.Id)));
        }
        return filas;
    }

    private static string NombreCompleto(string? nombre, string? primerApellido, string? segundoApellido) =>
        string.Join(' ', new[] { nombre, primerApellido, segundoApellido }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
}
