namespace Gente360.Dominio.Expediente.AccionesPersonal;

/// <summary>Validacion pura de una accion de personal contra el nombramiento vigente (sin I/O).</summary>
public static class ReglasMovimiento
{
    public const string ErrorClaseSalarial =
        "Las acciones de aumento por escala y de actualizaci\u00f3n de informaci\u00f3n se generan desde la escala salarial; no se crean a mano.";

    public static (bool Ok, string? Error) Validar(ClaseMovimiento clase, SolicitudAccionPersonal destino, Nombramiento? vigente)
    {
        // Inc 38: la clase se evalua ANTES que el vigente; las salariales solo las genera la escala.
        if (clase.EsSalarial())
            return (false, ErrorClaseSalarial);

        if (vigente is null)
            return (false, "La persona no tiene un nombramiento vigente sobre el cual aplicar la acci\u00f3n; sin nombramiento vigente.");

        if (destino.FechaEfectiva <= vigente.VigenciaDesde)
            return (false, "La fecha efectiva debe ser posterior al inicio del nombramiento vigente.");

        // Decision Inc 11 (ruling 4.2): el nombramiento destino debe ocupar una plaza (se valida su calce al aplicar).
        if (destino.PlazaIdDestino is null)
            return (false, "La acci\u00f3n debe indicar la plaza que ocupar\u00e1 el nombramiento destino.");

        return clase switch
        {
            ClaseMovimiento.Traslado => destino.UnidadId != vigente.UnidadId
                ? (true, null) : (false, "El traslado exige una unidad distinta a la del nombramiento vigente."),
            ClaseMovimiento.CambioJornada => destino.Jornada != vigente.Jornada
                ? (true, null) : (false, "El cambio de jornada exige una jornada distinta a la vigente."),
            ClaseMovimiento.CambioCondicion => destino.Condicion != vigente.Condicion
                ? (true, null) : (false, "El cambio de condici\u00f3n exige una condici\u00f3n distinta a la vigente."),
            ClaseMovimiento.Ascenso or ClaseMovimiento.Reasignacion => destino.Puesto != vigente.Puesto || destino.Clase != vigente.Clase
                ? (true, null) : (false, "El movimiento exige un puesto o una clase distintos a los vigentes."),
            ClaseMovimiento.Prorroga => ValidarProrroga(destino, vigente),
            _ => (false, "Clase de movimiento no soportada."),
        };
    }

    private static (bool Ok, string? Error) ValidarProrroga(SolicitudAccionPersonal destino, Nombramiento vigente)
    {
        if (vigente.Condicion != Condicion.PlazoFijo)
            return (false, "La pr\u00f3rroga solo aplica a un nombramiento vigente a plazo fijo.");
        if (destino.VigenciaHastaDestino is not { } hasta)
            return (false, "La pr\u00f3rroga exige la nueva fecha de fin de vigencia del nombramiento.");
        if (hasta <= destino.FechaEfectiva)
            return (false, "La nueva fecha de fin de vigencia debe ser posterior a la fecha efectiva.");
        return (true, null);
    }
}
