namespace Gente360.Dominio.Firma;

/// <summary>Que se firma: una constancia oficial, la resolucion de una accion de personal o una version del Manual de Puestos.</summary>
public enum TipoFirma { ConstanciaOficial, ResolucionAccion, ManualPuesto }

/// <summary>Estado de la solicitud de firma en RUBRICA.</summary>
public enum EstadoFirma { Enviada, Firmada, NoCompletada, Cancelada }
