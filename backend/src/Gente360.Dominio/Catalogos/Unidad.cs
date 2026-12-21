namespace Gente360.Dominio.Catalogos;

/// <summary>Unidad organizativa jerarquica de una institucion (por institucion, con RLS).</summary>
public class Unidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public long? PadreId { get; set; }
    /// <summary>Persona que ejerce la jefatura. Sin FK hasta que exista la entidad Persona.</summary>
    public long? JefaturaPersonaId { get; set; }
    public bool Activo { get; set; } = true;
    /// <summary>Tipo organizativo (Direccion, Departamento...). Opcional.</summary>
    public long? TipoUnidadId { get; set; }
    /// <summary>Nivel jerarquico (0 = cima).</summary>
    public int NivelJerarquico { get; set; }
    public Unidad? Padre { get; set; }
    public List<Unidad> Hijos { get; set; } = [];

    /// <summary>
    /// Todas las unidades bajo esta (hijos, nietos...), sin incluirla. Requiere el arbol cargado.
    /// Recorrido iterativo, tolerante a ciclos corruptos (cada unidad se visita una sola vez).
    /// </summary>
    public IReadOnlyList<Unidad> Descendientes()
    {
        var vistos = new HashSet<Unidad>(ReferenceEqualityComparer.Instance) { this };
        var resultado = new List<Unidad>();
        var pila = new Stack<Unidad>(Hijos);
        while (pila.Count > 0)
        {
            var u = pila.Pop();
            if (!vistos.Add(u)) continue;
            resultado.Add(u);
            foreach (var h in u.Hijos) pila.Push(h);
        }
        return resultado;
    }

    /// <summary>
    /// Ancestros de esta unidad, del padre inmediato a la raiz, sin incluirla. Requiere la cadena de Padre cargada.
    /// Tolerante a ciclos corruptos (cada unidad se visita una sola vez).
    /// </summary>
    public IReadOnlyList<Unidad> Ancestros()
    {
        var vistos = new HashSet<Unidad>(ReferenceEqualityComparer.Instance) { this };
        var resultado = new List<Unidad>();
        for (var u = Padre; u is not null && vistos.Add(u); u = u.Padre)
            resultado.Add(u);
        return resultado;
    }
}
