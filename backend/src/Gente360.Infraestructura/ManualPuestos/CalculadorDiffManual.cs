using Gente360.Dominio.ManualPuestos;

namespace Gente360.Infraestructura.ManualPuestos;

/// <summary>Calcula los campos modificados de una version de la descripcion respecto de la que reemplaza (RQ 08-08).</summary>
public static class CalculadorDiffManual
{
    public sealed record Cambio(string Campo, string? ValorAnterior, string? ValorNuevo);

    /// <summary>Campos escalares + un campo por tipo de item ("Items.Experiencia", textos en orden separados por salto de linea).</summary>
    private static List<(string Campo, string? Valor)> Aplanar(DescripcionPuesto d, IEnumerable<ItemDescripcionPuesto> items)
    {
        var l = new List<(string, string?)>
        {
            ("Proposito", d.Proposito), ("ResultadosEsperados", d.ResultadosEsperados), ("ImpactoGestion", d.ImpactoGestion),
            ("RelacionesTrabajo", d.RelacionesTrabajo), ("ActivosEquipoMateriales", d.ActivosEquipoMateriales),
            ("IndependenciaFuncional", d.IndependenciaFuncional), ("SupervisionEjercida", d.SupervisionEjercida),
            ("MedioAmbiente", d.MedioAmbiente), ("ExigenciasFisicas", d.ExigenciasFisicas),
            ("CatalogoGradoAcademicoId", d.CatalogoGradoAcademicoId?.ToString()), ("PolizaFidelidad", d.PolizaFidelidad ? "S\u00ed" : "No"),
            ("PersonalACargo", d.PersonalACargo), ("Categoria", d.Categoria), ("Observacion", d.Observacion),
        };
        var lista = items.ToList();
        foreach (var tipo in Enum.GetValues<TipoItemDescripcion>())
        {
            var textos = lista.Where(i => i.Tipo == tipo).OrderBy(i => i.Orden).Select(i => i.Texto).ToList();
            l.Add(($"Items.{tipo}", textos.Count == 0 ? null : string.Join("\n", textos)));
        }
        return l;
    }

    /// <summary>Sin version anterior, todos los campos con valor figuran con ValorAnterior null.</summary>
    public static List<Cambio> Calcular(DescripcionPuesto? anterior, IEnumerable<ItemDescripcionPuesto> itemsAnterior,
        DescripcionPuesto nueva, IEnumerable<ItemDescripcionPuesto> itemsNueva)
    {
        var n = Aplanar(nueva, itemsNueva);
        if (anterior is null) return n.Where(x => x.Valor is not null).Select(x => new Cambio(x.Campo, null, x.Valor)).ToList();
        var a = Aplanar(anterior, itemsAnterior).ToDictionary(x => x.Campo, x => x.Valor);
        return n.Where(x => !string.Equals(a[x.Campo], x.Valor, StringComparison.Ordinal))
            .Select(x => new Cambio(x.Campo, a[x.Campo], x.Valor)).ToList();
    }
}
