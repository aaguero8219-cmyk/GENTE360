namespace Gente360.Dominio.Expediente;

/// <summary>Tipos de evento de la linea de tiempo del expediente. El orden numerico desempata eventos de una misma fecha.</summary>
public enum TipoEventoLineaTiempo { Ingreso = 0, Nombramiento = 1, Grado = 2, Certificacion = 3, Cese = 4 }

/// <summary>Hito del expediente (RF-EXP-13): fecha, tipo y descripcion legible.</summary>
public sealed record EventoLineaTiempo(DateOnly Fecha, TipoEventoLineaTiempo Tipo, string Descripcion);
