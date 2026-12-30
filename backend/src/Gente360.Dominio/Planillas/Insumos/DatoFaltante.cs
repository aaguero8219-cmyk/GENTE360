namespace Gente360.Dominio.Planillas.Insumos;

/// <summary>Bloquea = el calculo (Inc 35) no podra calcular a esa persona; Alerta = se calcula y se informa (R14).</summary>
public enum SeveridadDato { Bloquea, Alerta }

/// <summary>
/// Un dato faltante o inconsistente de la planilla. <see cref="PersonaId"/> es null en los datos de la institucion (por
/// ejemplo, sin calendario). El mensaje nunca lleva montos; la referencia es un id o un codigo.
/// </summary>
public sealed record DatoFaltante(string Codigo, SeveridadDato Severidad, long? PersonaId, string? Persona, string Mensaje, string? Referencia);
