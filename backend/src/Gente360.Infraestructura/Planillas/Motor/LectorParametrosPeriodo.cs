using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Dominio.Planillas.Parametros;

namespace Gente360.Infraestructura.Planillas.Motor;

/// <summary>
/// Parametros legales del periodo para el motor (Inc 35). Solo valores APROBADOS que rigen al inicio del periodo (una propuesta
/// nunca se lee: queda como ausente y el motor falla cerrado con parametro_no_aprobado donde haga falta). SinValidar reune los
/// codigos aprobados que la institucion marco con validacion pendiente (RequiereRevision).
/// </summary>
public sealed class LectorParametrosPeriodo(IParametrosLegales parametros)
{
    public static readonly string[] CodigosTasa =
    [
        "SEM_OBRERO", "IVM_OBRERO", "BP_OBRERO", "SEM_PATRONO", "IVM_PATRONO", "BP_PATRONO", "ASIGNACIONES_FAMILIARES", "IMAS", "INA",
        "BP_PATRONO_LPT", "FCL", "OPC", "INS_LPT",
    ];

    public async Task<ParametrosPeriodo> LeerAsync(long inst, PeriodoPago periodo, CancellationToken ct)
    {
        var fecha = periodo.Desde;
        var sinValidar = new HashSet<string>(StringComparer.Ordinal);
        var cambian = new HashSet<string>(StringComparer.Ordinal);

        async Task<ValorParametro?> Leer(string codigo, TipoParametro tipo)
        {
            var p = await parametros.VigenteParaAsync(inst, codigo, fecha, ct);
            // Otra version aprobada (o el fin de la vigente) dentro del periodo: el motor lee la del inicio y avisa.
            if (periodo.Hasta > fecha)
            {
                var fin = await parametros.VigenteParaAsync(inst, codigo, periodo.Hasta, ct);
                if (fin?.Parametro.Id != p?.Parametro.Id || fin?.Origen != p?.Origen) cambian.Add(codigo);
            }
            if (p is null || p.Parametro.Tipo != tipo) return null;
            if (p.RequiereRevision) sinValidar.Add(codigo);
            return p.Parametro.Valor;
        }

        var tasas = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var c in CodigosTasa)
            if ((await Leer(c, TipoParametro.Tasa))?.Tasa is { } t) tasas[c] = t;

        var renta = (await Leer("RENTA_TRAMOS", TipoParametro.Tramos))?.Tramos?.Select(t => new TramoRenta(t.Desde, t.Hasta, t.Tasa)).ToList();
        var hijo = (await Leer("RENTA_CREDITO_HIJO", TipoParametro.Monto))?.Monto;
        var conyuge = (await Leer("RENTA_CREDITO_CONYUGE", TipoParametro.Monto))?.Monto;
        var minimo = (await Leer("MINIMO_INEMBARGABLE", TipoParametro.Monto))?.Monto;

        var limites = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var c in new[] { AplicadorRebajos.PensionTope, AplicadorRebajos.EmbargoFraccion1, AplicadorRebajos.EmbargoFraccion2 })
            if ((await Leer(c, TipoParametro.Tasa))?.Tasa is { } t) limites[c] = t;
        if ((await Leer(AplicadorRebajos.EmbargoMultiplo, TipoParametro.Monto))?.Monto is { } m) limites[AplicadorRebajos.EmbargoMultiplo] = m;

        return new ParametrosPeriodo(tasas, renta, hijo, conyuge, minimo, limites.Count == 0 ? null : limites, sinValidar, cambian);
    }
}
