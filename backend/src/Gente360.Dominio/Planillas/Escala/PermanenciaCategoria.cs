namespace Gente360.Dominio.Planillas.Escala;

/// <summary>Nombramiento de una persona reducido a lo que importa para la permanencia: vigencia [Desde, Hasta) y categoría de su plaza.</summary>
public sealed record TramoNombramiento(long Id, DateOnly Desde, DateOnly? Hasta, long? CategoriaSalarialId);

/// <summary>
/// Permanencia de una persona en una categoría salarial (Inc 38, §7.1): la cadena de nombramientos consecutivos en la misma
/// categoría. Un traslado, una prórroga o un cambio de jornada crean otro nombramiento pero no la cortan; un hueco de un día
/// (reingreso) o un cambio de categoría sí.
/// </summary>
public static class PermanenciaCategoria
{
    /// <summary>
    /// Inicio de la cadena de nombramientos consecutivos (Hasta del anterior == Desde del siguiente; Hasta es exclusivo) de la
    /// persona en la MISMA categoría que el nombramiento dado. Null si el nombramiento no está en la lista o no tiene categoría.
    /// Si hay dos candidatos contiguos, gana el de mayor Id. Un día de hueco corta la cadena (reingreso).
    /// </summary>
    public static DateOnly? Inicio(IReadOnlyList<TramoNombramiento> deLaPersona, long nombramientoId)
    {
        var actual = deLaPersona.FirstOrDefault(t => t.Id == nombramientoId);
        if (actual?.CategoriaSalarialId is not { } categoria) return null;
        var vistos = new HashSet<long> { actual.Id };
        while (true)
        {
            var desde = actual.Desde;
            var anterior = deLaPersona
                .Where(t => t.CategoriaSalarialId == categoria && t.Hasta == desde && !vistos.Contains(t.Id))
                .MaxBy(t => t.Id);
            if (anterior is null) return actual.Desde;
            vistos.Add(anterior.Id);
            actual = anterior;
        }
    }

    /// <summary>
    /// Fin (exclusivo) de la permanencia que contiene al nombramiento dado: se recorre hacia adelante la cadena de nombramientos
    /// consecutivos en la MISMA categoría (Desde del siguiente == Hasta del actual; con dos candidatos gana el de mayor Id) y se
    /// devuelve el Hasta del último. Null si la permanencia sigue abierta (o si el nombramiento no está o no tiene categoría).
    /// Un cambio de categoría (ascenso, reasignación) o un día de hueco la cortan: desde esa fecha la persona ya no está en ella
    /// (decisión del usuario, 31 de diciembre de 2026: el aumento de escala cuenta solo hasta el día anterior al cambio).
    /// </summary>
    public static DateOnly? Fin(IReadOnlyList<TramoNombramiento> deLaPersona, long nombramientoId)
    {
        var actual = deLaPersona.FirstOrDefault(t => t.Id == nombramientoId);
        if (actual?.CategoriaSalarialId is not { } categoria) return null;
        var vistos = new HashSet<long> { actual.Id };
        while (true)
        {
            if (actual.Hasta is not { } hasta) return null;
            var siguiente = deLaPersona
                .Where(t => t.CategoriaSalarialId == categoria && t.Desde == hasta && !vistos.Contains(t.Id))
                .MaxBy(t => t.Id);
            if (siguiente is null) return hasta;
            vistos.Add(siguiente.Id);
            actual = siguiente;
        }
    }
}
