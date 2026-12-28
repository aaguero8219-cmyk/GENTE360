using System.Globalization;
using System.Text;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;

namespace Gente360.Dominio.Carrera;

/// <summary>Resultado de un requisito en el semaforo del estudio (HU-CAR-11).</summary>
public enum ResultadoRequisito { Cumple, NoCumple, PorRevisar }

/// <summary>De donde sale el requisito del puesto: manual vigente de la clase, indicado a mano por el analista, o sin definir todavia.</summary>
public enum OrigenRequisitoPuesto { ManualVigente, IndicadoAMano, SinDefinir }

/// <summary>Requisito del puesto contra el que se comparan los atestados (HU-CAR-09): grado requerido y capacitaciones exigidas, con su fuente.</summary>
public sealed record RequisitoPuesto(OrigenRequisitoPuesto Origen, NivelGrado? GradoRequerido, IReadOnlyList<string> Capacitaciones, string Fuente);

/// <summary>Juicio de afinidad con el puesto. Solo vale con fundamento escrito.</summary>
public sealed record JuicioAfinidad(bool? Afin, string? Fundamento);

/// <summary>Atestado de la solicitud, ya resuelto a los datos que necesita el estudio (Nivel solo en grados; Modalidad/Financiamiento/FechaInicio solo en cursos).</summary>
/// <param name="TieneComprobantePago">Cursos: hay un comprobante de pago amarrado al atestado. Falla segura: sin dato, no.</param>
/// <param name="Verificado">El atestado sigue verificado al estudiar (pudo reabrirse tras presentar la solicitud). Falla segura: sin dato, no.</param>
public sealed record AtestadoEstudio(string Tipo, long Id, string Nombre, NivelGrado? Nivel, ModalidadCapacitacion? Modalidad,
    OrigenFinanciamiento Financiamiento, DateOnly? FechaInicio, bool ReconocidoPreviamente, JuicioAfinidad? Afinidad,
    bool TieneComprobantePago = false, bool Verificado = false);

/// <param name="Esquema">Decision del control de salario global (null = no evaluada).</param>
/// <param name="Condicion">Condicion del nombramiento vigente (null si no hay).</param>
/// <param name="ProporcionJornada">Fraccion de tiempo completo de la jornada del nombramiento (null = sin jornada catalogada).</param>
/// <param name="AnioEvaluacion">Anio de la evaluacion que se exige (el anterior al estudio).</param>
/// <param name="FechaBachillerato">Fecha de obtencion del bachillerato universitario de la persona (null = no consta).</param>
public sealed record EntradaEstudio(DecisionGlobal? Esquema, string? EsquemaMotivo, bool TieneNombramiento, Condicion? Condicion,
    decimal? ProporcionJornada, int AnioEvaluacion, EvaluacionAnual? Evaluacion, RequisitoPuesto RequisitoPuesto, DateOnly? FechaBachillerato,
    IReadOnlyList<AtestadoEstudio> Atestados);

/// <summary>Un renglon del semaforo. <c>Legal</c>: su incumplimiento es un tope duro (impide aprobar), no solo una luz amarilla.</summary>
public sealed record ItemSemaforo(string Codigo, string Etiqueta, ResultadoRequisito Resultado, bool Legal, string Detalle, string? AtestadoTipo = null, long? AtestadoId = null);

/// <summary>La experiencia no suma puntos nuevos (HU-CAR-07); se muestra con la norma que lo explica.</summary>
public sealed record ExperienciaEstudio(decimal Puntos, string Norma);

public sealed class ResultadoEstudio(IReadOnlyList<ItemSemaforo> items, OrigenRequisitoPuesto origen, ExperienciaEstudio experiencia)
{
    public IReadOnlyList<ItemSemaforo> Items { get; } = items;
    public OrigenRequisitoPuesto OrigenRequisitos { get; } = origen;
    public ExperienciaEstudio Experiencia { get; } = experiencia;

    /// <summary>Requisitos legales incumplidos: tope duro. Mientras exista alguno no se puede aprobar.</summary>
    public IReadOnlyList<string> Bloqueos => Items.Where(i => i.Legal && i.Resultado == ResultadoRequisito.NoCumple).Select(i => i.Detalle).ToList();

    /// <summary>Items que aun exigen criterio del analista (por revisar).</summary>
    public IReadOnlyList<string> Pendientes => Items.Where(i => i.Resultado == ResultadoRequisito.PorRevisar).Select(i => i.Detalle).ToList();

    /// <summary>Se puede aprobar si ningun requisito legal incumple y nada queda por revisar.</summary>
    public bool PuedeAprobar => Bloqueos.Count == 0 && Pendientes.Count == 0;

    /// <summary>Un atestado puntua solo si TODOS sus renglones cumplen (los NoCumple no legales lo excluyen con causa; los PorRevisar lo dejan pendiente).</summary>
    public bool EsElegible(string tipo, long id) =>
        Items.Where(i => i.AtestadoTipo == tipo && i.AtestadoId == id).All(i => i.Resultado == ResultadoRequisito.Cumple);

    /// <summary>Primer motivo por el que un atestado no puntua (null si es elegible).</summary>
    public string? MotivoNoElegible(string tipo, long id) =>
        Items.Where(i => i.AtestadoTipo == tipo && i.AtestadoId == id && i.Resultado != ResultadoRequisito.Cumple)
            .OrderBy(i => i.Resultado == ResultadoRequisito.NoCumple ? 0 : 1).Select(i => i.Detalle).FirstOrDefault();
}

/// <summary>
/// Estudio y validacion de requisitos de una solicitud de carrera (Inc 27, HU-CAR-07/09/11). Puro: sin I/O ni reloj; el orquestador
/// (EstudioCarrera) reune los datos. Requisitos LEGALES (tope duro): esquema salarial, puesto, jornada, evaluacion y reconocimiento unico.
/// Los de cada atestado (titulo requisito, financiamiento, fecha del curso, afinidad) excluyen el atestado del puntaje pero no bloquean la aprobacion.
/// </summary>
public static class EvaluadorRequisitos
{
    /// <summary>Norma que explica por que la experiencia no aporta puntos nuevos (spec 8; analisis normativo, seccion Experiencia).</summary>
    public const string NormaExperiencia =
        "La experiencia profesional o docente no genera puntos nuevos de carrera profesional: la Ley 9635 la elimin\u00f3 y el Decreto 42945-H y la " +
        "Resoluci\u00f3n DG-064-2008 no la incluyen entre los factores vigentes. Solo se conservan los puntos hist\u00f3ricos migrados con su resoluci\u00f3n y rige originales.";

    private const decimal JornadaMinima = 0.5m;

    public static ResultadoEstudio Evaluar(EntradaEstudio e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var items = new List<ItemSemaforo>
        {
            Esquema(e), Puesto(e), Jornada(e), Evaluacion(e),
        };
        foreach (var a in e.Atestados)
        {
            if (!a.Verificado)
                items.Add(Item("Verificacion", "Verificaci\u00f3n del atestado", ResultadoRequisito.PorRevisar, false, $"'{a.Nombre}' ya no est\u00e1 verificado: verif\u00edquelo de nuevo antes de resolver.", a));
            items.Add(Titulo(e.RequisitoPuesto, a));
            if (a.Tipo == "Capacitacion")
            {
                if (a.Modalidad is ModalidadCapacitacion.Asistencia or ModalidadCapacitacion.Impartido)
                    items.Add(Item("Modalidad", "Modalidad del curso", ResultadoRequisito.NoCumple, false, $"El curso '{a.Nombre}' es de asistencia o impartido: no genera puntos.", a));
                items.Add(Financiamiento(a));
                if (a.Financiamiento == OrigenFinanciamiento.Propio) items.Add(Comprobante(a));
                items.Add(FechaCurso(e.FechaBachillerato, a));
            }
            items.Add(Unico(a));
            items.Add(Afinidad(a));
        }
        return new ResultadoEstudio(items, e.RequisitoPuesto.Origen, new ExperienciaEstudio(0m, NormaExperiencia));
    }

    private static ItemSemaforo Item(string codigo, string etiqueta, ResultadoRequisito r, bool legal, string detalle, AtestadoEstudio? a = null) =>
        new(codigo, etiqueta, r, legal, detalle, a?.Tipo, a?.Id);

    private static ItemSemaforo Esquema(EntradaEstudio e)
    {
        const string et = "Esquema salarial";
        var motivo = string.IsNullOrWhiteSpace(e.EsquemaMotivo) ? "" : " " + e.EsquemaMotivo;
        return e.Esquema switch
        {
            DecisionGlobal.Permite => Item("EsquemaSalarial", et, ResultadoRequisito.Cumple, true, "El esquema salarial admite puntos nuevos." + motivo),
            DecisionGlobal.NoRecibePuntos or DecisionGlobal.BloqueaNuevos or DecisionGlobal.PasaASalarioGlobal =>
                Item("EsquemaSalarial", et, ResultadoRequisito.NoCumple, true, "El esquema salarial no admite puntos nuevos." + motivo),
            null => Item("EsquemaSalarial", et, ResultadoRequisito.PorRevisar, true, "El esquema salarial no se ha evaluado."),
            _ => Item("EsquemaSalarial", et, ResultadoRequisito.PorRevisar, true, "El esquema salarial requiere revisi\u00f3n." + motivo),
        };
    }

    private static ItemSemaforo Puesto(EntradaEstudio e)
    {
        const string et = "Puesto";
        if (!e.TieneNombramiento)
            return Item("Puesto", et, ResultadoRequisito.NoCumple, true, "La persona no tiene un nombramiento vigente.");
        return e.Condicion is Condicion.Propiedad or Condicion.Interino
            ? Item("Puesto", et, ResultadoRequisito.Cumple, true, $"Puesto en {e.Condicion.ToString()!.ToLowerInvariant()}.")
            : Item("Puesto", et, ResultadoRequisito.NoCumple, true, "El puesto debe estar en propiedad o interino.");
    }

    private static ItemSemaforo Jornada(EntradaEstudio e)
    {
        const string et = "Jornada";
        if (e.ProporcionJornada is not { } p)
            return Item("Jornada", et, ResultadoRequisito.PorRevisar, true, "El nombramiento no tiene una jornada catalogada: verifique que sea de al menos medio tiempo.");
        return p >= JornadaMinima
            ? Item("Jornada", et, ResultadoRequisito.Cumple, true, "La jornada es de al menos medio tiempo.")
            : Item("Jornada", et, ResultadoRequisito.NoCumple, true, "La jornada es inferior a medio tiempo.");
    }

    private static ItemSemaforo Evaluacion(EntradaEstudio e)
    {
        const string et = "Evaluaci\u00f3n del desempe\u00f1o";
        if (e.Evaluacion is not { } ev)
            return Item("Evaluacion", et, ResultadoRequisito.PorRevisar, true, $"No consta la evaluaci\u00f3n del desempe\u00f1o de {e.AnioEvaluacion}.");
        return ev.HabilitaAjusteAnioSiguiente()
            ? Item("Evaluacion", et, ResultadoRequisito.Cumple, true, $"Evaluaci\u00f3n {e.AnioEvaluacion}: {ev.Calificacion}.")
            : Item("Evaluacion", et, ResultadoRequisito.NoCumple, true, $"La evaluaci\u00f3n {e.AnioEvaluacion} ({ev.Calificacion}) es inferior a Muy Bueno y no tiene excepci\u00f3n justificada.");
    }

    /// <summary>
    /// Si el atestado es requisito del puesto (true), no lo es (false) o no se puede determinar (null, por revisar). Reusa la misma
    /// comparacion del semaforo (T16) para la revision por movimientos de personal (T20).
    /// </summary>
    public static bool? EsRequisitoDelPuesto(RequisitoPuesto req, AtestadoEstudio a) => Titulo(req, a).Resultado switch
    {
        ResultadoRequisito.NoCumple => true,
        ResultadoRequisito.Cumple => false,
        _ => null,
    };

    private static ItemSemaforo Titulo(RequisitoPuesto req, AtestadoEstudio a)
    {
        const string et = "T\u00edtulo o capacitaci\u00f3n requisito del puesto";
        var pendiente = Item("TituloRequisito", et, ResultadoRequisito.PorRevisar, false,
            $"Indique a mano el requisito del puesto y su fuente para comparar '{a.Nombre}'.", a);
        if (req.Origen == OrigenRequisitoPuesto.SinDefinir) return pendiente;
        if (req.Origen == OrigenRequisitoPuesto.IndicadoAMano && string.IsNullOrWhiteSpace(req.Fuente)) return pendiente;
        var fuente = req.Origen == OrigenRequisitoPuesto.ManualVigente ? "el manual vigente" : $"lo indicado a mano ({req.Fuente.Trim()})";

        if (a.Tipo == "GradoAcademico")
        {
            if (a.Nivel is null)
                return Item("TituloRequisito", et, ResultadoRequisito.PorRevisar, false, $"No se pudo determinar el nivel del t\u00edtulo '{a.Nombre}'.", a);
            if (req.GradoRequerido is null)
                return Item("TituloRequisito", et, ResultadoRequisito.PorRevisar, false, $"No se pudo interpretar el grado que exige el puesto seg\u00fan {fuente}; ind\u00edquelo a mano.", a);
            return a.Nivel == req.GradoRequerido
                ? Item("TituloRequisito", et, ResultadoRequisito.NoCumple, false, $"El t\u00edtulo '{a.Nombre}' es requisito del puesto seg\u00fan {fuente}: no otorga puntos.", a)
                : Item("TituloRequisito", et, ResultadoRequisito.Cumple, false, $"El t\u00edtulo '{a.Nombre}' no es requisito del puesto ({fuente}).", a);
        }

        var esRequisito = req.Capacitaciones.Any(c => Coincide(c, a.Nombre));
        return esRequisito
            ? Item("TituloRequisito", et, ResultadoRequisito.NoCumple, false, $"La capacitaci\u00f3n '{a.Nombre}' es requisito del puesto seg\u00fan {fuente}: no otorga puntos.", a)
            : Item("TituloRequisito", et, ResultadoRequisito.Cumple, false, $"La capacitaci\u00f3n '{a.Nombre}' no es requisito del puesto ({fuente}).", a);
    }

    private static ItemSemaforo Financiamiento(AtestadoEstudio a)
    {
        const string et = "Financiamiento del curso";
        return a.Financiamiento switch
        {
            OrigenFinanciamiento.Propio => Item("Financiamiento", et, ResultadoRequisito.Cumple, false, "El curso lo pag\u00f3 la persona.", a),
            OrigenFinanciamiento.SinDeclarar => Item("Financiamiento", et, ResultadoRequisito.PorRevisar, false, $"El curso '{a.Nombre}' no declara qui\u00e9n lo pag\u00f3.", a),
            _ => Item("Financiamiento", et, ResultadoRequisito.NoCumple, false, $"El curso '{a.Nombre}' lo financi\u00f3 una instituci\u00f3n p\u00fablica o fue gratuito: no otorga puntos.", a),
        };
    }

    private static ItemSemaforo Comprobante(AtestadoEstudio a)
    {
        const string et = "Comprobante de pago";
        return a.TieneComprobantePago
            ? Item("ComprobantePago", et, ResultadoRequisito.Cumple, false, "Consta el comprobante de pago del curso.", a)
            : Item("ComprobantePago", et, ResultadoRequisito.NoCumple, false, $"Falta el comprobante de pago del curso '{a.Nombre}': sin \u00e9l no otorga puntos. Devuelva la solicitud para que lo adjunte.", a);
    }

    private static ItemSemaforo FechaCurso(DateOnly? bachillerato, AtestadoEstudio a)
    {
        const string et = "Fecha del curso";
        if (bachillerato is not { } b || a.FechaInicio is not { } f)
            return Item("FechaCurso", et, ResultadoRequisito.PorRevisar, false, "No consta la fecha del bachillerato o la del curso: verifique que sea posterior al bachillerato.", a);
        return f >= b
            ? Item("FechaCurso", et, ResultadoRequisito.Cumple, false, "El curso es posterior al bachillerato universitario.", a)
            : Item("FechaCurso", et, ResultadoRequisito.NoCumple, false, $"El curso '{a.Nombre}' es anterior al bachillerato universitario: no otorga puntos.", a);
    }

    private static ItemSemaforo Unico(AtestadoEstudio a)
    {
        const string et = "Reconocimiento \u00fanico";
        return a.ReconocidoPreviamente
            ? Item("ReconocimientoUnico", et, ResultadoRequisito.NoCumple, true, $"'{a.Nombre}' ya fue reconocido: cada atestado se reconoce una sola vez (art. 9 del Decreto 42945-H).", a)
            : Item("ReconocimientoUnico", et, ResultadoRequisito.Cumple, true, "El atestado no tiene un reconocimiento previo.", a);
    }

    private static ItemSemaforo Afinidad(AtestadoEstudio a)
    {
        const string et = "Afinidad con el puesto";
        if (a.Afinidad is not { Afin: { } afin } j || string.IsNullOrWhiteSpace(j.Fundamento))
            return Item("Afinidad", et, ResultadoRequisito.PorRevisar, false, $"Valore la afinidad de '{a.Nombre}' con el puesto y escriba el fundamento.", a);
        return afin
            ? Item("Afinidad", et, ResultadoRequisito.Cumple, false, "Af\u00edn al puesto: " + j.Fundamento!.Trim(), a)
            : Item("Afinidad", et, ResultadoRequisito.NoCumple, false, $"'{a.Nombre}' no es af\u00edn al puesto: " + j.Fundamento!.Trim(), a);
    }

    /// <summary>
    /// Deduce el nivel (NivelGrado) del nombre de un grado del catalogo (NivelAcademico o CatalogoGradoAcademico). Solo niveles universitarios
    /// que otorgan puntos; el "bachillerato en educacion media", tecnicos, etc. no se interpretan (null: lo resuelve el analista).
    /// </summary>
    public static NivelGrado? NivelGradoDesdeNombre(string? nombre)
    {
        if (string.IsNullOrWhiteSpace(nombre)) return null;
        var n = Normalizar(nombre);
        if (n.Contains("media")) return null;
        if (n.Contains("doctor")) return NivelGrado.Doctorado;
        if (n.Contains("maestr")) return NivelGrado.Maestria;
        if (n.Contains("especialidad")) return NivelGrado.Especialidad;
        if (n.Contains("licenc")) return NivelGrado.Licenciatura;
        if (n.Contains("bachiller")) return NivelGrado.Bachillerato;
        return null;
    }

    private static bool Coincide(string requisito, string nombre)
    {
        var r = Normalizar(requisito);
        var n = Normalizar(nombre);
        return r.Length > 0 && n.Length > 0 && (n.Contains(r) || r.Contains(n));
    }

    private static string Normalizar(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString().Trim();
    }
}
