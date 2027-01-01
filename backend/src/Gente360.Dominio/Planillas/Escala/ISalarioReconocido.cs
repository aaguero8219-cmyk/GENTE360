using Gente360.Dominio.Planillas.Insumos;

namespace Gente360.Dominio.Planillas.Escala;

/// <summary>De dónde sale la base: de una acción de escala aplicada (regla 1) o de la escala de partida (regla 2).</summary>
public enum OrigenSalarioReconocido { Accion, EscalaDePartida }

/// <summary>
/// Salario base reconocido de un nombramiento a una fecha (Inc 38, §7.1). <c>RigeDesde</c>: con origen <c>Accion</c>, el
/// <c>rige_desde</c> de la fila aplicada; con <c>EscalaDePartida</c>, la fecha de partida (la mayor entre el inicio de la
/// permanencia y la primera aplicación de escala).
/// </summary>
public sealed record SalarioBase(decimal Monto, EsquemaSalarial Esquema, OrigenSalarioReconocido Origen, long EscalaId, int EscalaNumero,
    DateOnly RigeDesde, long CategoriaSalarialId);

/// <summary>Lectura del salario base reconocido (costura del motor de planilla, Inc 35: la base sale de aquí y no de IEscalaSalarial).</summary>
public interface ISalarioReconocido
{
    /// <summary>
    /// Base del nombramiento a la fecha (regla 7.1). Null: nombramiento inexistente, sin plaza o categoría, fecha anterior al inicio
    /// de la permanencia, fecha igual o posterior al fin de la permanencia (cambio de categoría o hueco: la base la da el
    /// nombramiento siguiente), o sin escala aprobada con esa categoría a la fecha de partida. El motor debe pedir la base con el
    /// nombramiento vigente en cada fecha: así un aumento aplicado cuenta solo en [rige_desde, día del cambio de categoría)
    /// (decisión del usuario, 31 de diciembre de 2026).
    /// </summary>
    Task<SalarioBase?> BaseAsync(long institucionId, long nombramientoId, DateOnly fecha, CancellationToken ct);
}
