namespace Gente360.Dominio.Firma;

/// <summary>
/// Que se firma: una constancia oficial, la resolucion de una accion de personal, una version del Manual de Puestos, la
/// resolucion de una solicitud de carrera profesional o la resolución salarial de una acción de escala (Inc 38: lleva montos,
/// se archiva como confidencial).
/// </summary>
public enum TipoFirma { ConstanciaOficial, ResolucionAccion, ManualPuesto, ResolucionCarrera, ResolucionAccionSalarial }

/// <summary>Estado de la solicitud de firma en RUBRICA.</summary>
public enum EstadoFirma { Enviada, Firmada, NoCompletada, Cancelada }
