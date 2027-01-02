using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Corridas;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Dominio.Planillas.Novedades;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using TramoNombramiento = Gente360.Dominio.Planillas.Motor.TramoNombramiento;

namespace Gente360.Infraestructura.Planillas.Motor;

/// <summary>
/// Unica capa que lee la base para armar lo que el motor puro calcula (Inc 35, spec 7.0 a 7.2). Una persona = un insumo (varios
/// nombramientos vigentes a la vez se suman). El periodo se parte en tramos donde cambia cualquier dato (nombramiento, monto de la
/// escala, jornada, componente, plus del puesto, punto de carrera, valor del punto, version del concepto). Solo entra lo APROBADO
/// (rebajas, componentes, creditos, cuenta, novedades, parametros). Cargas en bloque por institucion y periodo, sin N+1: primero
/// Gente 360 (nombramientos, jornadas, carrera) y despues planilla; consultas secuenciales sobre el mismo contexto.
/// Lo que no se puede resolver (sin concepto base, concepto de carrera o de rebajo sin version vigente...) no se omite: el insumo
/// lleva <c>ErrorInsumos</c> y el motor deja a la persona con ese error.
/// </summary>
public sealed class ArmadorInsumosPersona(IFuenteInsumos fuente, IEscalaSalarial escala, IEstructuraSalarial estructura,
    IParametrosLegales parametros, Gente360DbContext general, PlanillasDbContext db)
{
    public const string CodigoConceptoBase = "SALARIO_BASE";
    public const string CodigoMinimoInembargable = "MINIMO_INEMBARGABLE";
    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);

    private sealed record CompSeg(ComponentePersona C, DateOnly D, DateOnly H, long? PlazaId);

    private static DateOnly FechaCR(DateTimeOffset t) => DateOnly.FromDateTime(t.UtcDateTime.Add(OffsetCR));

    public async Task<IReadOnlyList<(long PersonaId, InsumosPersona Insumos)>> ArmarAsync(long inst, PeriodoPago periodo, CancellationToken ct)
    {
        var d0 = periodo.Desde;
        var h0 = periodo.Hasta;

        // ---- 1) Gente 360: nombramientos que tocan algun dia del periodo (consulta por rango, sin muestreo; un nombramiento es una fila).
        var noms = (await fuente.NombramientosEnRangoAsync(inst, d0, h0, ct)).ToDictionary(n => n.NombramientoId);
        if (noms.Count == 0) return [];
        var personas = noms.Values.Select(n => n.PersonaId).Distinct().OrderBy(x => x).ToList();

        var jornadaIds = noms.Values.Where(n => n.JornadaId != null).Select(n => n.JornadaId!.Value).Distinct().ToList();
        var jornadas = jornadaIds.Count == 0
            ? new Dictionary<long, decimal?>()
            : await general.Jornadas.AsNoTracking().Where(j => j.InstitucionId == inst && jornadaIds.Contains(j.Id))
                .ToDictionaryAsync(j => j.Id, j => j.Proporcion, ct);
        var reconocimientos = await general.Reconocimientos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && personas.Contains(r.PersonaId) && r.Estado == EstadoReconocimiento.Vigente
                && r.Rige <= h0 && (r.UltimoDiaPago == null || r.UltimoDiaPago >= d0))
            .ToListAsync(ct);
        var valoresPunto = await general.ValoresPuntoCarrera.AsNoTracking()
            .Where(v => v.InstitucionId == inst && v.VigenteDesde <= h0 && (v.VigenteHasta == null || v.VigenteHasta >= d0))
            .OrderBy(v => v.VigenteDesde).ToListAsync(ct);

        // ---- 2) Planilla.
        var fechasEscala = await db.EscalasSalariales.AsNoTracking()
            .Where(e => e.InstitucionId == inst && e.Estado == EstadoEscala.Aprobada && e.FechaAplicacion != null && e.FechaAplicacion > d0 && e.FechaAplicacion <= h0)
            .Select(e => e.FechaAplicacion!.Value).Distinct().ToListAsync(ct);

        var perfiles = await db.PerfilesPago.AsNoTracking()
            .Where(x => x.InstitucionId == inst && personas.Contains(x.PersonaId) && x.Estado == EstadoPropuesta.Aprobado
                && x.VigenteDesde <= h0 && (x.VigenteHasta == null || x.VigenteHasta > d0))
            .ToListAsync(ct);
        var componentes = await db.ComponentesPersona.AsNoTracking()
            .Where(c => c.InstitucionId == inst && personas.Contains(c.PersonaId) && c.Estado == EstadoPropuesta.Aprobado
                && c.VigenteDesde <= h0 && (c.VigenteHasta == null || c.VigenteHasta > d0))
            .ToListAsync(ct);
        var plusIds = componentes.Select(c => c.PlusId).Distinct().ToList();
        var pluses = plusIds.Count == 0
            ? new Dictionary<long, PlusSalarial>()
            : await db.Pluses.AsNoTracking().Where(p => p.InstitucionId == inst && plusIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var cuentas = await db.CuentasPago.AsNoTracking()
            .Where(c => c.InstitucionId == inst && personas.Contains(c.PersonaId) && c.Estado == EstadoPropuesta.Aprobado
                && c.VigenteDesde <= h0 && (c.VigenteHasta == null || c.VigenteHasta > d0))
            .Select(c => c.PersonaId).Distinct().ToListAsync(ct);
        var creditos = await db.CreditosFiscales.AsNoTracking()
            .Where(c => c.InstitucionId == inst && personas.Contains(c.PersonaId) && c.Estado == EstadoPropuesta.Aprobado
                && c.VigenteDesde <= h0 && (c.VigenteHasta == null || c.VigenteHasta > h0))
            .Select(c => new { c.PersonaId, c.Tipo, c.DependienteIdentificacion }).ToListAsync(ct);
        var rebajos = await db.RebajosPersona.AsNoTracking()
            .Where(r => r.InstitucionId == inst && personas.Contains(r.PersonaId) && r.Estado == EstadoPropuesta.Aprobado
                && r.VigenteDesde <= h0 && (r.VigenteHasta == null || r.VigenteHasta > d0))
            .ToListAsync(ct);
        var manuales = await db.Novedades.AsNoTracking()
            .Where(n => n.InstitucionId == inst && personas.Contains(n.PersonaId) && n.Tipo == TipoNovedadPlanilla.PagoManual
                && n.Estado == EstadoNovedad.Aprobada && n.FechaRige >= d0 && n.FechaRige <= h0)
            .ToListAsync(ct);

        // Conceptos y versiones aprobadas de la institucion (tabla pequena; una lectura).
        var conceptos = await db.Conceptos.AsNoTracking().Where(c => c.InstitucionId == inst).ToDictionaryAsync(c => c.Id, ct);
        var versiones = (await db.ConceptoVersiones.AsNoTracking().Where(v => v.InstitucionId == inst && v.Estado == EstadoPropuesta.Aprobado).ToListAsync(ct))
            .GroupBy(v => v.ConceptoId).ToDictionary(g => g.Key, g => g.ToList());

        ConceptoPago? PagoDe(long conceptoId, DateOnly fecha)
        {
            if (!conceptos.TryGetValue(conceptoId, out var c) || !versiones.TryGetValue(conceptoId, out var vs)) return null;
            var v = ConceptoVersion.VigenteEn(vs, fecha);
            return v is null ? null : new ConceptoPago(c.Id, c.Codigo, c.Nombre, v.Cotiza, v.GravaRenta, v.SumaAguinaldo, v.SumaSalarioEscolar, v.PermiteSalarioGlobal, v.Orden);
        }
        ConceptoPago? PagoDeOrigen(OrigenConcepto origen, string? codigo, DateOnly fecha) =>
            conceptos.Values.Where(c => c.Naturaleza == NaturalezaConcepto.Pago && (c.Origen == origen || (codigo != null && c.Codigo == codigo)))
                .OrderBy(c => c.Origen == origen ? 0 : 1).ThenBy(c => c.Id)
                .Select(c => PagoDe(c.Id, fecha)).FirstOrDefault(x => x != null);

        // Pluses del puesto (solo si algun componente se calcula por la estructura): fechas de cambio por plaza.
        var plazaIds = noms.Values.Where(n => n.PlazaId != null).Select(n => n.PlazaId!.Value).Distinct().ToList();
        var cortesPlaza = new Dictionary<long, List<DateOnly>>();
        if (componentes.Any(c => c.Monto == null) && plazaIds.Count > 0)
        {
            var inicio = new DateTimeOffset(d0.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).Add(-OffsetCR);
            var fin = new DateTimeOffset(h0.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).Add(-OffsetCR);
            var asignaciones = await db.PlusesPuesto.AsNoTracking()
                .Where(a => a.InstitucionId == inst && plazaIds.Contains(a.PlazaId) && a.AsignadoEn < fin && (a.RetiradoEn == null || a.RetiradoEn >= inicio))
                .ToListAsync(ct);
            var asigIds = asignaciones.Select(a => a.Id).ToList();
            var valoresPuesto = asigIds.Count == 0
                ? []
                : await db.ValoresPlusPuesto.AsNoTracking()
                    .Where(v => v.InstitucionId == inst && asigIds.Contains(v.PlusPuestoId) && v.VigenteDesde <= h0 && (v.VigenteHasta == null || v.VigenteHasta > d0))
                    .ToListAsync(ct);
            foreach (var a in asignaciones)
            {
                var l = cortesPlaza.TryGetValue(a.PlazaId, out var x) ? x : cortesPlaza[a.PlazaId] = [];
                l.Add(FechaCR(a.AsignadoEn));
                if (a.RetiradoEn is { } r) l.Add(FechaCR(r));
                foreach (var v in valoresPuesto.Where(v => v.PlusPuestoId == a.Id))
                {
                    l.Add(v.VigenteDesde);
                    if (v.VigenteHasta is { } vh) l.Add(vh);
                }
            }
        }

        // ---- 3) Planes por persona: cortes, segmentos y segmentos de componentes (pide la estructura en bloque despues).
        var perfilDe = perfiles.GroupBy(p => p.PersonaId).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.VigenteDesde).First());
        var planes = new List<(long Persona, List<NombramientoInsumo> Noms, List<(DateOnly D, DateOnly H)> Segs, List<CompSeg> CompSegs)>();
        var necesarios = new HashSet<(long Plaza, DateOnly Fecha)>();
        var componentesDe = componentes.ToLookup(c => c.PersonaId);
        var reconocimientosDe = reconocimientos.ToLookup(r => r.PersonaId);
        foreach (var grupo in noms.Values.GroupBy(n => n.PersonaId).OrderBy(g => g.Key))
        {
            var lista = grupo.OrderBy(n => n.NombramientoId).ToList();
            var cortes = new SortedSet<DateOnly> { d0 };
            void Cortar(DateOnly? f) { if (f is { } v && v > d0 && v <= h0) cortes.Add(v); }
            foreach (var f in fechasEscala) Cortar(f);
            foreach (var n in lista)
            {
                Cortar(n.VigenciaDesde);
                Cortar(n.VigenciaHasta);
                if (n.PlazaId is { } pz && cortesPlaza.TryGetValue(pz, out var cp)) foreach (var f in cp) Cortar(f);
            }
            var propios = componentesDe[grupo.Key].ToList();
            foreach (var c in propios)
            {
                Cortar(c.VigenteDesde);
                Cortar(c.VigenteHasta);
                if (pluses.TryGetValue(c.PlusId, out var plus) && plus.ConceptoId is { } cid && versiones.TryGetValue(cid, out var vs))
                    foreach (var v in vs) { Cortar(v.VigenteDesde); Cortar(v.VigenteHasta); }
            }
            foreach (var r in reconocimientosDe[grupo.Key])
            {
                Cortar(r.Rige);
                if (r.UltimoDiaPago is { } u) Cortar(u.AddDays(1));
            }
            if (reconocimientosDe[grupo.Key].Any())
                foreach (var v in valoresPunto) { Cortar(v.VigenteDesde); if (v.VigenteHasta is { } vh) Cortar(vh.AddDays(1)); }
            foreach (var v in versiones.Values.SelectMany(x => x).Where(v => conceptos.TryGetValue(v.ConceptoId, out var c) && c.Origen == OrigenConcepto.CarreraProfesional))
                if (reconocimientosDe[grupo.Key].Any()) { Cortar(v.VigenteDesde); Cortar(v.VigenteHasta); }

            var lc = cortes.ToList();
            var segs = lc.Select((c, i) => (D: c, H: i + 1 < lc.Count ? lc[i + 1].AddDays(-1) : h0)).ToList();
            var compSegs = new List<CompSeg>();
            foreach (var c in propios.OrderBy(c => c.Id))
            {
                var ch = c.VigenteHasta is { } vh ? vh.AddDays(-1) : h0;
                foreach (var s in segs)
                {
                    var d = s.D > c.VigenteDesde ? s.D : c.VigenteDesde;
                    var h = s.H < ch ? s.H : ch;
                    if (d > h) continue;
                    var activo = lista.FirstOrDefault(n => n.PlazaId != null && n.VigenciaDesde <= d && (n.VigenciaHasta == null || n.VigenciaHasta > d));
                    compSegs.Add(new CompSeg(c, d, h, activo?.PlazaId));
                    if (c.Monto == null && activo?.PlazaId is { } pl) necesarios.Add((pl, d));
                }
            }
            planes.Add((grupo.Key, lista, segs, compSegs));
        }

        // ---- 4) Estructura salarial en bloque, una llamada por fecha distinta (Inc 34, regla unica evaluada a la fecha del tramo).
        var puestos = new Dictionary<(long Plaza, DateOnly Fecha), EstructuraPuesto>();
        foreach (var g in necesarios.GroupBy(x => x.Fecha).OrderBy(g => g.Key))
        {
            var r = await estructura.PuestosAsync(inst, g.Select(x => x.Plaza).ToList(), g.Key, ct);
            foreach (var (plaza, e) in r) puestos[(plaza, g.Key)] = e;
        }

        // ---- 5) Parametros que dependen de la fecha de recepcion de cada embargo.
        var minimos = new Dictionary<DateOnly, decimal?>();
        foreach (var f in rebajos.Where(r => conceptos.TryGetValue(r.ConceptoId, out var c) && c.ClaseRebajo == ClaseRebajo.Embargo).Select(r => r.RecibidoEn).Distinct())
            minimos[f] = (await parametros.VigenteParaAsync(inst, CodigoMinimoInembargable, f, ct))?.Parametro.Valor.Monto;

        // ---- 6) Segunda quincena: lo que la primera ya retuvo (corrida Terminada del mismo mes).
        Dictionary<long, (decimal Base, decimal Renta)>? previa = null;
        var corridaPrevia = false;
        HashSet<long> conErrorPrevio = [];
        var segunda = periodo.Frecuencia == FrecuenciaPago.Quincenal && PeriodoCalculo.De(periodo).NumeroEnMes == 2;
        if (segunda)
        {
            previa = [];
            var inicioMes = new DateOnly(d0.Year, d0.Month, 1);
            var q1 = await db.Periodos.AsNoTracking()
                .Where(p => p.InstitucionId == inst && p.Frecuencia == FrecuenciaPago.Quincenal && p.Desde == inicioMes)
                .Select(p => (long?)p.Id).FirstOrDefaultAsync(ct);
            var corrida = q1 is null ? null : await db.Corridas.AsNoTracking()
                .Where(c => c.InstitucionId == inst && c.PeriodoId == q1 && c.Estado == EstadoCorrida.Terminada)
                .Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);
            if (corrida is { } cid)
            {
                corridaPrevia = true;
                var todos = await db.ResultadosPersona.AsNoTracking()
                    .Where(r => r.InstitucionId == inst && r.CorridaId == cid)
                    .Select(r => new { r.Id, r.PersonaId, r.ConError }).ToListAsync(ct);
                conErrorPrevio = todos.Where(r => r.ConError).Select(r => r.PersonaId).ToHashSet();
                var res = todos.Where(r => !r.ConError).ToList();
                var resIds = res.Select(r => r.Id).ToList();
                var lineas = resIds.Count == 0
                    ? []
                    : await db.ResultadosLinea.AsNoTracking()
                        .Where(l => l.InstitucionId == inst && resIds.Contains(l.ResultadoId) && (l.Clase == ClaseLinea.Renta || l.GravaRenta))
                        .Select(l => new { l.ResultadoId, l.Clase, l.Monto, l.GravaRenta }).ToListAsync(ct);
                var porResultado = lineas.ToLookup(l => l.ResultadoId);
                foreach (var r in res)
                {
                    var propias = porResultado[r.Id].ToList();
                    previa[r.PersonaId] = (propias.Where(l => l.GravaRenta).Sum(l => l.Monto), propias.Where(l => l.Clase == ClaseLinea.Renta).Sum(l => l.Monto));
                }
            }
        }

        // ---- 7) Armado final (sincrono salvo la escala, con cache por categoria y fecha de escala).
        var escalas = new Dictionary<(long Cat, DateOnly Fecha), MontoEscala?>();
        var fechasBase = fechasEscala.Append(d0).OrderBy(x => x).ToList();
        async Task<MontoEscala?> Escala(long cat, DateOnly d)
        {
            var clave = fechasBase.Last(f => f <= d);
            if (!escalas.TryGetValue((cat, clave), out var m)) escalas[(cat, clave)] = m = await escala.MontoAprobadoAsync(inst, cat, clave, ct);
            return m;
        }

        // Conceptos de carrera (una vez, no por persona y tramo) y datos por persona agrupados de antemano.
        var conceptosCarrera = conceptos.Values
            .Where(c => c.Naturaleza == NaturalezaConcepto.Pago && c.Origen == OrigenConcepto.CarreraProfesional).Select(c => c.Id).ToList();
        var manualesDe = manuales.ToLookup(n => n.PersonaId);
        var rebajosDe = rebajos.ToLookup(r => r.PersonaId);
        var creditosDe = creditos.ToLookup(c => c.PersonaId);
        var conCuenta = cuentas.ToHashSet();

        var salida = new List<(long, InsumosPersona)>();
        foreach (var (personaId, lista, segs, compSegs) in planes)
        {
            string? error = null;
            void Fallar(string codigo) => error ??= codigo;

            // Nombramientos: un tramo por segmento y nombramiento (el motor funde los contiguos iguales).
            var tramos = new List<TramoNombramiento>();
            foreach (var n in lista)
            {
                var nh = n.VigenciaHasta is { } vh ? vh.AddDays(-1) : h0;
                decimal? proporcion = n.JornadaId is { } jid && jornadas.TryGetValue(jid, out var pj) ? pj : null;
                foreach (var s in segs)
                {
                    var d = s.D > n.VigenciaDesde ? s.D : n.VigenciaDesde;
                    var h = s.H < nh ? s.H : nh;
                    if (d > h) continue;
                    var m = n.CategoriaSalarialId is { } cat ? await Escala(cat, d) : null;
                    tramos.Add(new TramoNombramiento(n.NombramientoId, d, h, proporcion, m?.Monto,
                        m is null ? null : m.Tipo == TipoCategoriaSalarial.Global ? EsquemaSalarial.Global : EsquemaSalarial.Compuesto));
                }
            }

            var perfil = perfilDe.GetValueOrDefault(personaId);
            var esquema = perfil?.Esquema ?? tramos.FirstOrDefault(t => t.EsquemaEscala != null)?.EsquemaEscala ?? EsquemaSalarial.Compuesto;
            var baseConcepto = PagoDeOrigen(esquema == EsquemaSalarial.Global ? OrigenConcepto.SalarioGlobal : OrigenConcepto.SalarioBase, CodigoConceptoBase, d0);
            if (baseConcepto is null)
            {
                Fallar("sin_concepto_base");
                baseConcepto = new ConceptoPago(0, CodigoConceptoBase, "Salario base", true, true, true, true, true, 0);
            }

            // Componentes: monto propio (total mensual) o la regla unica del Inc 34 evaluada a la fecha del tramo.
            var comps = new List<ComponenteTramo>();
            foreach (var s in compSegs)
            {
                var plus = pluses.GetValueOrDefault(s.C.PlusId);
                var concepto = plus?.ConceptoId is { } cid ? PagoDe(cid, s.D) : null;
                decimal? monto;
                EstadoPlusPuesto? estado = null;
                if (s.C.Monto is { } propio) monto = propio;
                else
                {
                    var hallado = s.PlazaId is { } pz && puestos.TryGetValue((pz, s.D), out var e) ? e.Pluses.FirstOrDefault(p => p.PlusId == s.C.PlusId) : null;
                    if (hallado is null) { estado = EstadoPlusPuesto.SinValores; monto = null; }
                    else
                    {
                        estado = hallado.Resultado.Estado;
                        monto = CalculadorPlusPuesto.MontoPara(hallado.Resultado, s.C.Cantidad);
                    }
                }
                comps.Add(new ComponenteTramo(s.C.Id, s.D, s.H, monto, estado, concepto));
            }

            // Carrera: puntos del reconocimiento vigente x valor del punto vigente en el tramo, por el concepto de carrera.
            var carrera = new List<CarreraTramo>();
            foreach (var r in reconocimientosDe[personaId].OrderBy(r => r.Id))
            {
                var rh = r.UltimoDiaPago ?? h0;
                foreach (var s in segs)
                {
                    var d = s.D > r.Rige ? s.D : r.Rige;
                    var h = s.H < rh ? s.H : rh;
                    if (d > h) continue;
                    var vigentesCarrera = conceptosCarrera.Select(id => PagoDe(id, d)).Where(x => x != null).ToList();
                    if (vigentesCarrera.Count > 1) { Fallar("concepto_carrera_ambiguo"); continue; }
                    var concepto = vigentesCarrera.FirstOrDefault();
                    if (concepto is null) { Fallar("sin_concepto_carrera"); continue; }
                    // Sin valor del punto vigente en el tramo no se inventa uno (ni el del dia del reconocimiento): error.
                    var vp = valoresPunto.LastOrDefault(v => v.VigenteDesde <= d && (v.VigenteHasta == null || v.VigenteHasta >= d))?.Monto;
                    if (vp is null) { Fallar("sin_valor_punto_carrera"); continue; }
                    carrera.Add(new CarreraTramo(d, h, r.Puntos, vp.Value, concepto));
                }
            }

            var pagos = new List<PagoManual>();
            foreach (var n in manualesDe[personaId].OrderBy(n => n.Id))
            {
                var concepto = n.ConceptoId is { } cid && n.Monto is not null ? PagoDe(cid, n.FechaRige) : null;
                if (concepto is null) { Fallar("pago_manual_sin_concepto"); continue; }
                pagos.Add(new PagoManual(n.Id, n.FechaRige, n.Monto!.Value, concepto));
            }

            var rebs = new List<RebajoInsumo>();
            foreach (var r in rebajosDe[personaId].OrderBy(r => r.Id))
            {
                var desde = r.VigenteDesde > d0 ? r.VigenteDesde : d0;
                var hasta = r.VigenteHasta is { } vh && vh.AddDays(-1) < h0 ? vh.AddDays(-1) : h0;
                var concepto = PagoDe(r.ConceptoId, desde);
                var clase = conceptos.GetValueOrDefault(r.ConceptoId)?.ClaseRebajo;
                if (concepto is null || clase is null) { Fallar("rebajo_sin_concepto_vigente"); continue; }
                decimal? minimo = clase == ClaseRebajo.Embargo ? minimos.GetValueOrDefault(r.RecibidoEn) : null;
                rebs.Add(new RebajoInsumo(r.Id, concepto, clase.Value, r.Forma, r.Monto, r.Tasa, r.SaldoInicial, r.RecibidoEn, desde, hasta, minimo));
            }

            var hijos = creditosDe[personaId].Where(c => c.Tipo == TipoCreditoFiscal.Hijo).Select(c => c.DependienteIdentificacion).Distinct().Count();
            var conyuges = creditosDe[personaId].Where(c => c.Tipo == TipoCreditoFiscal.Conyuge).Select(c => c.DependienteIdentificacion).Distinct().Count();
            var (baseAnt, retenido) = previa is not null && previa.TryGetValue(personaId, out var p) ? p : (0m, 0m);
            // Sin corrida terminada de la primera quincena (o sin resultado valido de la persona), el motor calcula la segunda como si fuera igual.
            var sinCalcular = segunda && !corridaPrevia;
            var conError = segunda && corridaPrevia && conErrorPrevio.Contains(personaId);

            salida.Add((personaId, new InsumosPersona(personaId, tramos, perfil?.Esquema, baseConcepto, comps, carrera, pagos, hijos, conyuges,
                conCuenta.Contains(personaId), rebs, baseAnt, retenido, sinCalcular, error, conError)));
        }
        return salida;
    }
}
