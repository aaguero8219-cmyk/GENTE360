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
    /// <summary>
    /// Solo perfil_pago (Inc 38, decisión del usuario del 1 de enero de 2027): un perfil Aprobado se anula UNA vez, únicamente
    /// por la reversión de un traslado a salario global cuya persona ya no estaba en la categoría en la fecha de rige. Deja de
    /// regir por completo y no se vuelve a tocar (trigger planilla.proteger_perfil_pago). Ninguna ruta manual lo pone.
    /// </summary>
    Anulado,
}
