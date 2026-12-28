namespace Gente360.Dominio.Firma;

/// <summary>Que se firma: una constancia oficial, la resolucion de una accion de personal, una version del Manual de Puestos o la resolucion de una solicitud de carrera profesional.</summary>
public enum TipoFirma { ConstanciaOficial, ResolucionAccion, ManualPuesto, ResolucionCarrera }

/// <summary>Estado de la solicitud de firma en RUBRICA.</summary>
public enum EstadoFirma { Enviada, Firmada, NoCompletada, Cancelada }
