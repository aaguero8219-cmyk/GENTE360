namespace Gente360.Dominio.Planillas.Parametros;

/// <summary>
/// Ciclo de una propuesta normativa: Propuesto -> Aprobado | Rechazado, resuelto por una persona distinta de quien
/// propone. Aprobado es inmutable salvo cerrar su vigencia (trigger planilla.proteger_aprobado).
/// </summary>
public enum EstadoPropuesta
{
    Propuesto,
    Aprobado,
    Rechazado,
}
