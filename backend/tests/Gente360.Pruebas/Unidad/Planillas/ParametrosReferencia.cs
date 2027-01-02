using Gente360.Dominio.Planillas.Motor;

namespace Gente360.Pruebas.Unidad.Planillas;

/// <summary>Valores copiados de docs/planillas/planillas-parametros-nacionales-2027.json.</summary>
public static class ParametrosReferencia
{
    public static ParametrosPeriodo Crear() => new(
        new Dictionary<string, decimal>
        {
            ["SEM_OBRERO"] = 0.0550m, ["IVM_OBRERO"] = 0.0433m, ["BP_OBRERO"] = 0.0100m,
            ["SEM_PATRONO"] = 0.0925m, ["IVM_PATRONO"] = 0.0558m, ["BP_PATRONO"] = 0.0025m,
            ["ASIGNACIONES_FAMILIARES"] = 0.0500m, ["IMAS"] = 0.0050m, ["INA"] = 0.0150m,
            ["BP_PATRONO_LPT"] = 0.0025m, ["FCL"] = 0.0150m, ["OPC"] = 0.0200m, ["INS_LPT"] = 0.0100m,
        },
        [
            new TramoRenta(0m, 923_000m, 0m),
            new TramoRenta(923_000m, 1_354_000m, 0.10m),
            new TramoRenta(1_354_000m, 2_377_000m, 0.15m),
            new TramoRenta(2_377_000m, 4_753_000m, 0.20m),
            new TramoRenta(4_753_000m, null, 0.25m),
        ],
        1_720m, 2_600m, null, null, new HashSet<string>());

    /// <summary>Referencia mas minimo inembargable y limites de rebajo (valores propuestos, Inc 35).</summary>
    public static ParametrosPeriodo ConRebajos(decimal? minimo = 284_730.00m, decimal pensionTope = 0.50m)
        => Crear() with
        {
            MinimoInembargable = minimo,
            LimitesRebajo = new Dictionary<string, decimal>
            {
                ["PENSION_TOPE"] = pensionTope, ["EMBARGO_FRACCION_1"] = 0.125m,
                ["EMBARGO_FRACCION_2"] = 0.25m, ["EMBARGO_MULTIPLO"] = 3m,
            },
        };
}
