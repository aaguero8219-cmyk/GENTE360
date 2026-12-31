using Gente360.Dominio.Planillas.Conceptos;

namespace Gente360.Dominio.Planillas.Motor;

/// <summary>Resultado de aplicar pensiones, embargos y voluntarias sobre el neto legal.</summary>
public sealed record ResultadoRebajos(string? CodigoError, IReadOnlyList<LineaResultado> Lineas, IReadOnlyList<string> Alertas, decimal Total, bool PensionParcial);

/// <summary>Spec 7.7: pension (por recibido_en) -> embargos (por recibido_en) -> voluntarias (por Orden del concepto).</summary>
public static class AplicadorRebajos
{
    public const string PensionTope = "PENSION_TOPE";
    public const string EmbargoFraccion1 = "EMBARGO_FRACCION_1";
    public const string EmbargoFraccion2 = "EMBARGO_FRACCION_2";
    public const string EmbargoMultiplo = "EMBARGO_MULTIPLO";

    /// <summary>Parte embargable de N con minimo M (ambos ya prorrateados al periodo).</summary>
    public static decimal ParteEmbargable(decimal n, decimal minimo, decimal fraccion1, decimal fraccion2, decimal multiplo)
    {
        if (n <= minimo) return 0m;
        var techo = multiplo * minimo;
        var primera = MotorPlanilla.Redondear((Math.Min(n, techo) - minimo) * fraccion1);
        var segunda = MotorPlanilla.Redondear(Math.Max(n - techo, 0m) * fraccion2);
        return primera + segunda;
    }

    public static ResultadoRebajos Aplicar(IReadOnlyList<RebajoInsumo> rebajos, decimal netoLegal, ParametrosPeriodo p, PeriodoCalculo periodo)
    {
        var lineas = new List<LineaResultado>();
        var alertas = new List<string>();
        void Alerta(string a) { if (!alertas.Contains(a)) alertas.Add(a); }

        var diasPeriodo = DiasComerciales.Contar(periodo.Desde, periodo.Hasta);
        var fraccion = diasPeriodo / 30m;

        // Solo los rebajos con algun dia dentro del periodo.
        var activos = rebajos
            .Select(r => (R: r, Dias: DiasComerciales.Contar(r.Desde > periodo.Desde ? r.Desde : periodo.Desde, r.Hasta < periodo.Hasta ? r.Hasta : periodo.Hasta)))
            .Where(x => x.Dias > 0).ToList();

        // Valor requerido por la forma: sin el no hay calculo posible.
        if (activos.Any(x => (x.R.Forma == FormaRebajo.Porcentaje && x.R.Tasa is null)
                          || (x.R.Forma == FormaRebajo.MontoFijo && x.R.MontoMensual is null)
                          || (x.R.Forma == FormaRebajo.ParteEmbargable && x.R.SaldoInicial is null)))
            return new ResultadoRebajos("rebajo_invalido", [], [], 0m, false);

        var lim = p.LimitesRebajo;
        decimal? Limite(string k) => lim is not null && lim.TryGetValue(k, out var v) ? v : null;

        var pensiones = activos.Where(x => x.R.Clase == ClaseRebajo.PensionAlimentaria).OrderBy(x => x.R.RecibidoEn).ThenBy(x => x.R.RebajoId).ToList();
        var embargos = activos.Where(x => x.R.Clase == ClaseRebajo.Embargo).OrderBy(x => x.R.RecibidoEn).ThenBy(x => x.R.RebajoId).ToList();
        var voluntarias = activos.Where(x => x.R.Clase == ClaseRebajo.Voluntario).OrderBy(x => x.R.Concepto.Orden).ThenBy(x => x.R.RecibidoEn).ThenBy(x => x.R.RebajoId).ToList();

        // Parametros necesarios: nunca se omite la rebaja ni se lee una propuesta.
        if (pensiones.Count > 0 && Limite(PensionTope) is null) return Falla();
        if (embargos.Count > 0
            && (Limite(EmbargoFraccion1) is null || Limite(EmbargoFraccion2) is null || Limite(EmbargoMultiplo) is null
                || embargos.Any(e => (e.R.MinimoInembargableAlRecibir ?? p.MinimoInembargable) is null)))
            return Falla();
        if (voluntarias.Count > 0 && p.MinimoInembargable is null) return Falla();

        var restante = netoLegal;
        var total = 0m;
        var pensionParcial = false;

        decimal Solicitado((RebajoInsumo R, int Dias) x)
        {
            var s = x.R.Forma == FormaRebajo.Porcentaje
                ? MotorPlanilla.Redondear(netoLegal * (x.R.Tasa ?? 0m) * x.Dias / diasPeriodo)
                : MotorPlanilla.Redondear((x.R.MontoMensual ?? 0m) * x.Dias / 30m);
            if (x.R.SaldoInicial is { } saldo) s = Math.Min(s, saldo);
            return s;
        }

        void Linea(RebajoInsumo r, decimal solicitado, decimal aplicado, string explicacion, bool pension)
        {
            lineas.Add(new LineaResultado(ClaseLinea.Rebajo, r.Concepto.Codigo, r.Concepto.Nombre, null, null,
                r.Forma == FormaRebajo.Porcentaje ? r.Tasa : null, aplicado, solicitado, explicacion, false, false, false, false));
            restante -= aplicado;
            total += aplicado;
            if (aplicado < solicitado || (r.Forma == FormaRebajo.ParteEmbargable && aplicado == 0m))
            {
                if (pension) { Alerta("pension_parcial"); pensionParcial = true; }
                else Alerta(aplicado == 0m ? "rebajo_no_aplicado" : "rebajo_parcial");
            }
        }

        // 1. Pensiones: tope PENSION_TOPE x neto legal, sin respetar el minimo inembargable.
        if (pensiones.Count > 0)
        {
            var tope = Limite(PensionTope)!.Value;
            var capPension = MotorPlanilla.Redondear(netoLegal * tope);
            var tomado = 0m;
            foreach (var x in pensiones)
            {
                var sol = Solicitado(x);
                var apl = Math.Max(0m, Math.Min(sol, Math.Min(capPension - tomado, restante)));
                tomado += apl;
                Linea(x.R, sol, apl, $"Pension alimentaria: solicitado {sol:0.00}, tope {tope:0.0000} x neto legal {netoLegal:0.00} = {capPension:0.00} (no respeta el minimo inembargable)", true);
            }
        }

        // 2. Embargos: parte embargable del neto legal menos pensiones, compartida, el mas antiguo primero.
        if (embargos.Count > 0)
        {
            var f1 = Limite(EmbargoFraccion1)!.Value;
            var f2 = Limite(EmbargoFraccion2)!.Value;
            var mult = Limite(EmbargoMultiplo)!.Value;
            var baseEmb = restante;
            var tomado = 0m;
            foreach (var x in embargos)
            {
                // Sin minimo aprobado a la fecha de recibido se usa el del periodo (protege a la persona) y queda una alerta.
                if (x.R.MinimoInembargableAlRecibir is null) Alerta("minimo_inembargable_al_recibir_ausente");
                var minimo = MotorPlanilla.Redondear((x.R.MinimoInembargableAlRecibir ?? p.MinimoInembargable)!.Value * fraccion);
                var parte = ParteEmbargable(baseEmb, minimo, f1, f2, mult);
                var cap = Math.Max(0m, parte - tomado);
                decimal sol;
                if (x.R.Forma == FormaRebajo.ParteEmbargable)
                {
                    // Vigente solo parte del periodo: la parte embargable se prorratea por los dias de la rebaja (spec 7.2).
                    var propia = x.Dias >= diasPeriodo ? cap : MotorPlanilla.Redondear(cap * x.Dias / diasPeriodo);
                    sol = Math.Min(propia, x.R.SaldoInicial!.Value);
                }
                else sol = Solicitado(x);
                var apl = Math.Max(0m, Math.Min(sol, Math.Min(cap, restante)));
                tomado += apl;
                Linea(x.R, sol, apl, $"Embargo: solicitado {sol:0.00}, parte embargable {parte:0.00} (minimo inembargable {minimo:0.00}, {f1:0.0000} hasta {mult:0.##} veces el minimo y {f2:0.0000} del exceso), disponible {cap:0.00}", false);
            }
        }

        // 3. Voluntarias: nunca dejan el neto bajo el minimo inembargable del periodo.
        if (voluntarias.Count > 0)
        {
            var piso = MotorPlanilla.Redondear(p.MinimoInembargable!.Value * fraccion);
            foreach (var x in voluntarias)
            {
                var sol = Solicitado(x);
                var disponible = Math.Max(0m, restante - piso);
                var apl = Math.Min(sol, disponible);
                Linea(x.R, sol, apl, $"Rebajo voluntario: solicitado {sol:0.00}, el neto no baja del minimo inembargable {piso:0.00}, disponible {disponible:0.00}", false);
            }
        }

        return new ResultadoRebajos(null, lineas, alertas, total, pensionParcial);

        static ResultadoRebajos Falla() => new("parametro_no_aprobado", [], [], 0m, false);
    }
}
