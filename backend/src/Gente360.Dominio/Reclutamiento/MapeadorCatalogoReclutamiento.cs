using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Plazas;

namespace Gente360.Dominio.Reclutamiento;

/// <summary>Mapeo puro de catalogos de G360 al contrato de RS. Regla R-25-1 de ocupacion de plaza.</summary>
public static class MapeadorCatalogoReclutamiento
{
    public static UnidadRs AUnidadRs(Unidad u) => new(u.Codigo, u.Nombre);

    public static PlazaRs APlazaRs(Plaza p, string unidadCodigo, bool tieneNombramientoVigente, string? ocupanteNombre, string? claseNombre)
    {
        var (estado, ocupante) = p.Estado switch
        {
            EstadoPlaza.Activa when tieneNombramientoVigente => ("Ocupada", ocupanteNombre),
            EstadoPlaza.Activa => ("Vacante", ""),
            _ => ("Especial", (string?)null),
        };
        return new PlazaRs(p.Numero, string.IsNullOrWhiteSpace(claseNombre) ? p.Clase : claseNombre, p.Clase, unidadCodigo,
            estado, ocupante, p.Jornada, p.CategoriaSalarial ?? "", null);
    }
}
