using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;

namespace Gente360.Infraestructura.Carrera;

/// <param name="Compuesto">Salario compuesto de referencia; null si no se evaluo.</param>
/// <param name="Global">Monto global de la categoria; null si no aplica.</param>
/// <param name="Excedente">Monto por encima del global (solo en RemiteAResolucion).</param>
public sealed record ResultadoGlobal(DecisionGlobal Decision, string Motivo, bool RequiereActualizarReferencia, decimal? Compuesto = null, decimal? Global = null, decimal? Excedente = null)
{
    public bool PermiteOtorgar => Decision == DecisionGlobal.Permite;
}

public interface IControlSalarioGlobal
{
    /// <summary>
    /// Filtro de salario global (spec 11). <paramref name="valorPunto"/> convierte los puntos nuevos a monto; <paramref name="hoy"/> (IReloj.HoyCR) y
    /// <paramref name="mesesValidez"/> (ParametrosCarrera.MesesValidezSalarioReferencia) fijan la vigencia del salario de referencia.
    /// </summary>
    ResultadoGlobal Evaluar(long personaId, decimal puntosNuevos, CategoriaSalarial? categoria, SalarioReferencia? salarioRef, decimal valorPunto, DateOnly hoy, int mesesValidez = 6);
}

/// <summary>
/// Reglas, en orden: (1) categoria Global =&gt; no recibe puntos; (2) sin monto global de la clase o sin salario de referencia =&gt; sin datos;
/// (3) referencia con mas de N meses =&gt; vencida (pide actualizar, no se decide); (4) compuesto &gt; global =&gt; bloquea nuevos; (5) compuesto = global =&gt;
/// pasa a salario global; (6) compuesto + puntos*valor &gt; global =&gt; se remite a resolucion; (7) en otro caso, permite.
/// </summary>
public sealed class ControlSalarioGlobal : IControlSalarioGlobal
{
    public ResultadoGlobal Evaluar(long personaId, decimal puntosNuevos, CategoriaSalarial? categoria, SalarioReferencia? salarioRef, decimal valorPunto, DateOnly hoy, int mesesValidez = 6)
    {
        if (categoria?.Tipo == TipoCategoriaSalarial.Global)
            return new(DecisionGlobal.NoRecibePuntos, "La persona tiene salario global: no recibe puntos de carrera profesional.", false);
        if (categoria?.MontoGlobal is not { } global)
            return new(DecisionGlobal.SinDatos, "La categor\u00eda salarial no tiene monto global definido.", salarioRef is null);
        if (salarioRef is null)
            return new(DecisionGlobal.SinDatos, "No hay salario de referencia: solicite a planilla el salario compuesto.", true, Global: global);
        if (salarioRef.RequiereActualizar(hoy, mesesValidez))
            return new(DecisionGlobal.ReferenciaVencida, $"El salario de referencia tiene m\u00e1s de {mesesValidez} meses: actual\u00edcelo antes de evaluar.", true, salarioRef.SalarioCompuestoTotal, global);

        var compuesto = salarioRef.SalarioCompuestoTotal;
        if (compuesto > global)
            return new(DecisionGlobal.BloqueaNuevos, "El salario compuesto supera el global: no recibe puntos nuevos (salvo derechos adquiridos).", false, compuesto, global);
        if (compuesto == global)
            return new(DecisionGlobal.PasaASalarioGlobal, "El salario compuesto iguala al global: la persona pasa a salario global.", false, compuesto, global);
        var proyectado = compuesto + puntosNuevos * valorPunto;
        if (proyectado > global)
            return new(DecisionGlobal.RemiteAResolucion, "Los puntos nuevos superar\u00edan el salario global: se remiten a resoluci\u00f3n.", false, compuesto, global, proyectado - global);
        return new(DecisionGlobal.Permite, "Los puntos nuevos no superan el salario global.", false, compuesto, global);
    }
}
