using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Pluses;

namespace Gente360.Dominio.Planillas.Motor;

public static class MotorPlanilla
{
    private sealed record Item(TramoNombramiento Tramo, ComponenteTramo Comp, DateOnly D, DateOnly H);

    public static ResultadoCalculo Calcular(InsumosPersona i, ParametrosPeriodo p, PeriodoCalculo periodo)
    {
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
        if (i.EsquemaPerfil is { } ep && tramos.Any(x => x.T.EsquemaEscala is { } ee && ee != ep))
            return Error("esquema_inconsistente");

        var segs = new List<Seg>();
        foreach (var (t, d, h) in tramos)
            segs.Add(new Seg("B", "Escala", i.ConceptoBase, t.BaseMensual!.Value, t.ProporcionJornada!.Value, d, h, $"Escala {i.ConceptoBase.Nombre}"));
        foreach (var it in items)
            segs.Add(new Seg("C" + it.Comp.ComponenteId, "Componente", it.Comp.Concepto!, it.Comp.MontoMensual!.Value, it.Tramo.ProporcionJornada!.Value, it.D, it.H, $"Componente {it.Comp.Concepto!.Nombre}"));
        for (var k = 0; k < i.Carrera.Count; k++)
        {
            var c = i.Carrera[k];
            foreach (var (t, td, th) in tramos)
            {
                var d = Max(td, c.Desde);
                var h = Min(th, c.Hasta);
                if (d > h) continue;
                segs.Add(new Seg("K" + k, "Carrera", c.Concepto, Redondear(c.Puntos * c.ValorPunto), t.ProporcionJornada!.Value, d, h,
                    $"Carrera: {c.Puntos} puntos x {c.ValorPunto}"));
            }
        }

        // Se funden tramos contiguos de la misma fuente con igual monto y jornada: un mes completo paga el monto mensual exacto.
        var lineas = new List<LineaResultado>();
        foreach (var g in segs.GroupBy(s => s.Clave))
        {
            Seg? cur = null;
            foreach (var s in g.OrderBy(s => s.D))
            {
                if (cur is not null && s.D <= cur.H.AddDays(1) && s.Mensual == cur.Mensual && s.Jornada == cur.Jornada)
                    cur = cur with { H = Max(cur.H, s.H) };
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

        var bruto = lineas.Sum(l => l.Monto);
        return new ResultadoCalculo(false, null, lineas, [], bruto, 0m, 0m, 0m, bruto, 0m, false);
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
