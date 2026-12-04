namespace Gente360.Dominio.Firma;

/// <summary>Que se firma: una constancia oficial o la resolucion de una accion de personal.</summary>
public enum TipoFirma { ConstanciaOficial, ResolucionAccion }

/// <summary>Estado de la solicitud de firma en RUBRICA.</summary>
public enum EstadoFirma { Enviada, Firmada, NoCompletada, Cancelada }
