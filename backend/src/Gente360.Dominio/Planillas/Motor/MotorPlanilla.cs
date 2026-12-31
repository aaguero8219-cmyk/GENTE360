using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Pluses;

namespace Gente360.Dominio.Planillas.Motor;

public static class MotorPlanilla
{
    private sealed record Item(TramoNombramiento Tramo, ComponenteTramo Comp, DateOnly D, DateOnly H);

    public static ResultadoCalculo Calcular(InsumosPersona i, ParametrosPeriodo p, PeriodoCalculo periodo)
    {
        // Error de armado de insumos (sin concepto base, etc.): la persona queda con error, nunca se omite.
        if (i.ErrorInsumos is not null) return Error(i.ErrorInsumos);

        // Tramos de nombramiento recortados al periodo.
        var tramos = new List<(TramoNombramiento T, DateOnly D, DateOnly H)>();
        foreach (var t in i.Nombramientos)
        {
            var d = Max(t.Desde, periodo.Desde);
            var h = Min(t.Hasta, periodo.Hasta);
            if (d <= h) tramos.Add((t, d, h));
        }

        // Componentes cruzados con tramos (solo los que pagan).
        var items = new List<Item>();
        foreach (var (t, td, th) in tramos)
            foreach (var c in i.Componentes)
            {
                var d = Max(td, c.Desde);
                var h = Min(th, c.Hasta);
                if (d > h) continue;
                if (c.EstadoInc34 is EstadoPlusPuesto.SoloInformativo or EstadoPlusPuesto.SegunCarrera) continue;
                items.Add(new Item(t, c, d, h));
            }

        // Errores, en el orden del contrato.
        if (tramos.Any(x => x.T.BaseMensual is null)) return Error("sin_escala");
        if (tramos.Any(x => x.T.ProporcionJornada is null)) return Error("jornada_sin_proporcion");
        if (items.Any(x => x.Comp.Concepto is null)) return Error("plus_sin_concepto");
        if (items.Any(x => x.Comp.EstadoInc34 is EstadoPlusPuesto.SinValores or EstadoPlusPuesto.SinEscala
                           || (x.Comp.MontoMensual is null && !(x.Comp.EstadoInc34 == EstadoPlusPuesto.NoAplicaSalarioGlobal && x.Tramo.EsquemaEscala == EsquemaSalarial.Global))))
            return Error("plus_sin_valor");
        if (items.Any(x => (x.Comp.EstadoInc34 == EstadoPlusPuesto.NoAplicaSalarioGlobal && x.Tramo.EsquemaEscala == EsquemaSalarial.Global)
                           || (x.Tramo.EsquemaEscala == EsquemaSalarial.Global && !x.Comp.Concepto!.PermiteSalarioGlobal)))
            return Error("componente_no_permitido_en_global");
        // La carrera profesional tampoco se paga con salario global si su concepto no lo permite (spec 7.2).
        if (i.Carrera.Any(c => !c.Concepto.PermiteSalarioGlobal
                               && tramos.Any(t => t.T.EsquemaEscala == EsquemaSalarial.Global && Max(t.D, c.Desde) <= Min(t.H, c.Hasta))))
            return Error("componente_no_permitido_en_global");
        if (i.EsquemaPerfil is { } ep && tramos.Any(x => x.T.EsquemaEscala is { } ee && ee != ep))
            return Error("esquema_inconsistente");

        // Pago base y componentes se atribuyen POR NOMBRAMIENTO (varios nombramientos simultaneos se suman, spec 7.0).
        var segs = new List<Seg>();
        foreach (var (t, d, h) in tramos)
            segs.Add(new Seg("B" + t.NombramientoId, "Escala", i.ConceptoBase, t.BaseMensual!.Value, t.ProporcionJornada!.Value, d, h, $"Escala {i.ConceptoBase.Nombre}"));
        foreach (var it in items)
            segs.Add(new Seg("C" + it.Comp.ComponenteId + "N" + it.Tramo.NombramientoId, "Componente", it.Comp.Concepto!, it.Comp.MontoMensual!.Value,
                it.Tramo.ProporcionJornada!.Value, it.D, it.H, $"Componente {it.Comp.Concepto!.Nombre}"));
        // La carrera es de la persona: se paga UNA vez con jornada = min(1, suma de las jornadas vigentes en cada tramo).
        for (var k = 0; k < i.Carrera.Count; k++)
        {
            var c = i.Carrera[k];
            var cortes = new SortedSet<DateOnly>();
            foreach (var (_, td, th) in tramos)
            {
                if (td >= c.Desde && td <= c.Hasta) cortes.Add(td);
                var sig = th.AddDays(1);
                if (sig >= c.Desde && sig <= c.Hasta) cortes.Add(sig);
            }
            cortes.Add(c.Desde);
            var lc = cortes.ToList();
            for (var n = 0; n < lc.Count; n++)
            {
                var d = lc[n];
                var h = n + 1 < lc.Count ? lc[n + 1].AddDays(-1) : c.Hasta;
                var suma = tramos.Where(t => t.D <= d && t.H >= h).Sum(t => t.T.ProporcionJornada!.Value);
                if (suma <= 0m) continue;
                segs.Add(new Seg("K" + k, "Carrera", c.Concepto, Redondear(c.Puntos * c.ValorPunto), Math.Min(1m, suma), d, h,
                    $"Carrera: {c.Puntos} puntos x {c.ValorPunto}"));
            }
        }

        // Se funden solo tramos ESTRICTAMENTE contiguos (nunca solapados) de la misma fuente y nombramiento con igual monto y
        // jornada: un mes completo paga el monto mensual exacto aunque otro dato parta el periodo.
        var lineas = new List<LineaResultado>();
        foreach (var g in segs.GroupBy(s => s.Clave))
        {
            Seg? cur = null;
            foreach (var s in g.OrderBy(s => s.D))
            {
                if (cur is not null && s.D == cur.H.AddDays(1) && s.Mensual == cur.Mensual && s.Jornada == cur.Jornada)
                    cur = cur with { H = s.H };
                else
                {
                    if (cur is not null) AgregarPago(lineas, cur);
                    cur = s;
                }
            }
            if (cur is not null) AgregarPago(lineas, cur);
        }

        foreach (var m in i.PagosManuales)
        {
            if (m.FechaRige < periodo.Desde || m.FechaRige > periodo.Hasta) continue;
            var monto = Redondear(m.Monto);
            lineas.Add(new LineaResultado(ClaseLinea.Pago, "PagoManual", m.Concepto.Nombre, null, null, null, monto, null,
                $"Pago manual {m.NovedadId}: {monto:0.00} con fecha de rige {m.FechaRige:yyyy-MM-dd}",
                m.Concepto.Cotiza, m.Concepto.GravaRenta, m.Concepto.SumaAguinaldo, m.Concepto.SumaSalarioEscolar));
        }

        return CargasYRenta(i, p, periodo, lineas);
    }

    private static readonly string[] CodigosPersona = ["SEM_OBRERO", "IVM_OBRERO", "BP_OBRERO"];
    private static readonly string[] CodigosPatrono =
        ["SEM_PATRONO", "IVM_PATRONO", "BP_PATRONO", "ASIGNACIONES_FAMILIARES", "IMAS", "INA", "BP_PATRONO_LPT", "FCL", "OPC", "INS_LPT"];

    private static readonly string[] RebajosUsados =
        ["MINIMO_INEMBARGABLE", AplicadorRebajos.PensionTope, AplicadorRebajos.EmbargoFraccion1, AplicadorRebajos.EmbargoFraccion2, AplicadorRebajos.EmbargoMultiplo];

    private static ResultadoCalculo CargasYRenta(InsumosPersona i, ParametrosPeriodo p, PeriodoCalculo periodo, List<LineaResultado> lineas)
    {
        if (periodo.Frecuencia is not (FrecuenciaPago.Mensual or FrecuenciaPago.Quincenal)
            || (periodo.Frecuencia == FrecuenciaPago.Quincenal && periodo.NumeroEnMes is not (1 or 2)))
            return Error("frecuencia_no_soportada");
        if (CodigosPersona.Concat(CodigosPatrono).Any(c => !p.Tasas.ContainsKey(c)) || p.Renta is null || p.Renta.Count == 0)
            return Error("parametro_no_aprobado");
        if ((i.CreditosHijo > 0 && p.CreditoHijo is null) || (i.CreditosConyuge > 0 && p.CreditoConyuge is null))
            return Error("parametro_no_aprobado");

        var bruto = lineas.Sum(l => l.Monto);
        var baseCargas = lineas.Where(l => l.Cotiza).Sum(l => l.Monto);
        var baseRenta = lineas.Where(l => l.GravaRenta).Sum(l => l.Monto);

        decimal cargas = 0m, patronales = 0m;
        foreach (var c in CodigosPersona)
        {
            var tasa = p.Tasas[c];
            var m = Redondear(baseCargas * tasa);
            cargas += m;
            lineas.Add(new LineaResultado(ClaseLinea.CargaPersona, c, c, baseCargas, null, tasa, m, null,
                $"{c}: {baseCargas:0.00} x {tasa:0.0000}", false, false, false, false));
        }
        foreach (var c in CodigosPatrono)
        {
            var tasa = p.Tasas[c];
            var m = Redondear(baseCargas * tasa);
            patronales += m;
            lineas.Add(new LineaResultado(ClaseLinea.CargaPatronal, c, c, baseCargas, null, tasa, m, null,
                $"{c}: {baseCargas:0.00} x {tasa:0.0000}", false, false, false, false));
        }

        var creditos = (p.CreditoHijo ?? 0m) * i.CreditosHijo + (p.CreditoConyuge ?? 0m) * i.CreditosConyuge;
        decimal renta; string expl; var exceso = false;
        var segundaSinPrimera = periodo.Frecuencia == FrecuenciaPago.Quincenal && periodo.NumeroEnMes == 2
            && (i.QuincenaAnteriorSinCalcular || i.QuincenaAnteriorConError);
        if (periodo.Frecuencia == FrecuenciaPago.Quincenal && (periodo.NumeroEnMes == 1 || segundaSinPrimera))
        {
            var mensual = ImpuestoMensual(p.Renta!, baseRenta * 2m, creditos);
            renta = Redondear(mensual / 2m);
            expl = $"Renta proyectada al mes: base de la quincena {baseRenta:0.00} x 2, se retiene la mitad";
        }
        else if (periodo.Frecuencia == FrecuenciaPago.Quincenal)
        {
            var baseMes = i.BaseRentaQuincenaAnterior + baseRenta;
            var enExceso = i.RentaRetenidaMes - ImpuestoMensual(p.Renta!, baseMes, creditos);
            exceso = enExceso > 0m;
            renta = Math.Max(0m, ImpuestoMensual(p.Renta!, baseMes, creditos) - i.RentaRetenidaMes);
            expl = $"Renta sobre la base real del mes {baseMes:0.00}, menos lo retenido en la quincena anterior";
        }
        else
        {
            renta = Redondear(ImpuestoMensual(p.Renta!, baseRenta, creditos));
            expl = $"Renta del mes sobre base {baseRenta:0.00}";
        }
        lineas.Add(new LineaResultado(ClaseLinea.Renta, "Renta", "Impuesto sobre la renta", baseRenta, null, null, renta, null, expl, false, false, false, false));

        var alertas = new List<string>();
        var usados = CodigosPersona.Concat(CodigosPatrono).Append("RENTA_TRAMOS").ToList();
        if (i.CreditosHijo > 0) usados.Add("RENTA_CREDITO_HIJO");
        if (i.CreditosConyuge > 0) usados.Add("RENTA_CREDITO_CONYUGE");
        if (usados.Any(p.SinValidar.Contains)) alertas.Add("parametro_sin_validar");
        if (exceso) alertas.Add("renta_retenida_en_exceso");
        if (segundaSinPrimera) alertas.Add(i.QuincenaAnteriorConError && !i.QuincenaAnteriorSinCalcular ? "quincena_anterior_con_error" : "quincena_anterior_sin_calcular");
        var cambian = p.CambianEnPeriodo is { Count: > 0 } cp && usados.Concat(i.Rebajos.Count > 0 ? RebajosUsados : []).Any(cp.Contains);
        if (cambian) alertas.Add("parametro_cambia_en_periodo");

        var netoLegal = bruto - cargas - renta;
        var reb = AplicadorRebajos.Aplicar(i.Rebajos, netoLegal, p, periodo);
        if (reb.CodigoError is not null) return Error(reb.CodigoError);
        lineas.AddRange(reb.Lineas);
        foreach (var a in reb.Alertas) alertas.Add(a);
        if (!i.TieneCuenta) alertas.Add("cuenta_ausente");
        if (p.MinimoInembargable is { } min
            && netoLegal < Redondear(min * DiasComerciales.Contar(periodo.Desde, periodo.Hasta) / 30m))
            alertas.Add("neto_bajo_minimo");

        var neto = netoLegal - reb.Total;
        if (neto < 0m) return Error("neto_negativo");
        return new ResultadoCalculo(false, null, lineas, alertas, bruto, cargas, renta, reb.Total, neto, patronales, exceso || reb.PensionParcial || cambian);
    }

    private static decimal ImpuestoMensual(IReadOnlyList<TramoRenta> tramos, decimal baseMensual, decimal creditos)
    {
        var imp = 0m;
        foreach (var t in tramos)
        {
            var tope = t.Hasta ?? decimal.MaxValue;
            var porcion = Math.Min(baseMensual, tope) - t.Desde;
            if (porcion > 0) imp += porcion * t.Tasa;
        }
        return Math.Max(0m, Redondear(imp) - creditos);
    }

    private sealed record Seg(string Clave, string Origen, ConceptoPago Concepto, decimal Mensual, decimal Jornada, DateOnly D, DateOnly H, string Desc);

    private static void AgregarPago(List<LineaResultado> lineas, Seg s)
    {
        var dias = DiasComerciales.Contar(s.D, s.H);
        if (dias == 0) return;
        lineas.Add(Pago(s.Concepto, s.Origen, s.Mensual, s.Jornada, dias, s.Desc));
    }

    private static LineaResultado Pago(ConceptoPago c, string origen, decimal mensual, decimal jornada, int dias, string desc)
    {
        var monto = Redondear(mensual * jornada * dias / 30m);
        return new LineaResultado(ClaseLinea.Pago, origen, c.Nombre, mensual, dias, null, monto, null,
            $"{desc}: {mensual:0.00} x jornada {jornada:0.####} x {dias}/30",
            c.Cotiza, c.GravaRenta, c.SumaAguinaldo, c.SumaSalarioEscolar);
    }

    private static ResultadoCalculo Error(string codigo) =>
        new(true, codigo, [], [], 0m, 0m, 0m, 0m, 0m, 0m, false);

    internal static decimal Redondear(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
