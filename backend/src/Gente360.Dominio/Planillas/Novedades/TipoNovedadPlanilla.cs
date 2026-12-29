namespace Gente360.Dominio.Planillas.Novedades;

/// <summary>
/// Que cambia para la planilla: ingreso (primer nombramiento de la persona), movimiento (nombramientos siguientes), cese,
/// alta/baja/cambio de carrera profesional, o pago manual (siempre con concepto de pago general).
/// </summary>
public enum TipoNovedadPlanilla
{
    Ingreso,
    Movimiento,
    Cese,
    CarreraAlta,
    CarreraBaja,
    CarreraCambio,
    PagoManual,
}
