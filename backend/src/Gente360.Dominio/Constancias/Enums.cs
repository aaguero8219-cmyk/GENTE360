namespace Gente360.Dominio.Constancias;

/// <summary>Tipo de constancia. Se persiste como cadena.</summary>
public enum TipoConstancia { Laboral, Salarial, TiempoLaborado, CarreraProfesional }

/// <summary>Estado de una constancia emitida. Se persiste como cadena.</summary>
public enum EstadoConstancia { Vigente, Anulada }

/// <summary>Motivo por el que no se pudo emitir una constancia.</summary>
public enum MotivoFalloEmision { SinNombramientoVigente, SinSalario, PersonaInactiva, TipoNoSoportado, SinPuntosCarrera }
