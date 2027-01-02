using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Planillas.Insumos;

namespace Gente360.Dominio.Planillas.Escala;

/// <summary>
/// MontoAnterior: salario reconocido en A-1 (base si Compuesto, global si Global). BaseNueva/GlobalNuevo: linea de la escala E.
/// PlusesAnterior/PlusesProyectado: componentes (porcentuales sobre la base anterior / nueva) + carrera; solo se exigen si se evalua el traslado.
/// </summary>
public sealed record EntradaAumento(EsquemaSalarial Esquema, decimal MontoAnterior, decimal? BaseNueva, decimal? GlobalNuevo,
    bool EscalaAplicaGlobal, decimal? PlusesAnterior, decimal? PlusesProyectado);

public sealed record DecisionAumento(ResultadoAumento Resultado, ClaseMovimiento Clase, EsquemaSalarial EsquemaNuevo, decimal MontoNuevo,
    decimal? CompuestoAnterior, decimal? CompuestoProyectado, decimal? MontoGlobalCategoria);

/// <summary>Regla pura (sin I/O) del resultado de una escala salarial para una persona (Inc 38, diseño 7.2).</summary>
public static class ReglaAumentoEscala
{
    /// <summary>True si hay que calcular el compuesto: Compuesto, la escala aplica global y la categoria tiene GlobalNuevo.</summary>
    public static bool EvaluaTraslado(EsquemaSalarial esquema, bool escalaAplicaGlobal, decimal? globalNuevo) =>
        esquema == EsquemaSalarial.Compuesto && escalaAplicaGlobal && globalNuevo is not null;

    /// <summary>Lanza ArgumentException si falta el monto que la rama necesita (el generador lo filtra antes).</summary>
    public static DecisionAumento Decidir(EntradaAumento e)
    {
        var anterior = R(e.MontoAnterior);

        if (e.Esquema == EsquemaSalarial.Global)
        {
            var nuevo = R(e.GlobalNuevo ?? throw new ArgumentException("Falta GlobalNuevo para el esquema Global.", nameof(e)));
            return Simple(anterior, nuevo, EsquemaSalarial.Global);
        }

        var baseNueva = R(e.BaseNueva ?? throw new ArgumentException("Falta BaseNueva para el esquema Compuesto.", nameof(e)));
        if (!EvaluaTraslado(e.Esquema, e.EscalaAplicaGlobal, e.GlobalNuevo))
            return Simple(anterior, baseNueva, EsquemaSalarial.Compuesto);

        var g = R(e.GlobalNuevo!.Value);
        var compAnt = R(anterior + R(e.PlusesAnterior ?? throw new ArgumentException("Falta PlusesAnterior.", nameof(e))));
        var compProy = R(baseNueva + R(e.PlusesProyectado ?? throw new ArgumentException("Falta PlusesProyectado.", nameof(e))));

        if (compAnt > g)
            return new(ResultadoAumento.Congelado, ClaseMovimiento.ActualizacionInformacion, EsquemaSalarial.Compuesto,
                anterior, compAnt, compProy, g);
        // Revision final (I-3 / C1): tambien al evaluar el traslado, si el monto nuevo no supera al reconocido no hay aumento
        // (escala con 0 % para el grupo, base ajustada a mano por debajo, o global igual a la base sin pluses): SinCambio en
        // Compuesto con el monto anterior, conservando la explicacion (compuestos y global de la categoria).
        var montoNuevo = compProy < g ? baseNueva : g;
        if (montoNuevo <= anterior)
            return new(ResultadoAumento.SinCambio, ClaseMovimiento.ActualizacionInformacion, EsquemaSalarial.Compuesto,
                anterior, compAnt, compProy, g);
        if (compProy < g)
            return new(ResultadoAumento.Aumento, ClaseMovimiento.AumentoEscala, EsquemaSalarial.Compuesto,
                baseNueva, compAnt, compProy, g);
        return new(ResultadoAumento.AumentoConTraslado, ClaseMovimiento.AumentoEscala, EsquemaSalarial.Global,
            g, compAnt, compProy, g);
    }

    private static DecisionAumento Simple(decimal anterior, decimal nuevo, EsquemaSalarial esquema) =>
        nuevo > anterior
            ? new(ResultadoAumento.Aumento, ClaseMovimiento.AumentoEscala, esquema, nuevo, null, null, null)
            : new(ResultadoAumento.SinCambio, ClaseMovimiento.ActualizacionInformacion, esquema, anterior, null, null, null);

    private static decimal R(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
