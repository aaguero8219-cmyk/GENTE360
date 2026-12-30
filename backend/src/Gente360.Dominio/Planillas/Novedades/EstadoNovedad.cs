namespace Gente360.Dominio.Planillas.Novedades;

/// <summary>
/// Estados de una novedad. Sincronizadas (ya aprobadas en su origen): Recibida, Sustituida (hay una version posterior) o
/// Error (no se pudo armar; se reintenta). Manuales (doble persona, R6): Propuesta, Aprobada, Rechazada o Anulada.
/// Las transiciones permitidas las impone el trigger planilla.proteger_novedad().
/// </summary>
public enum EstadoNovedad
{
    Recibida,
    Sustituida,
    Error,
    Propuesta,
    Aprobada,
    Rechazada,
    Anulada,
}
