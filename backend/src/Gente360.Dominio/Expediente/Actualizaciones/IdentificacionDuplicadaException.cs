namespace Gente360.Dominio.Expediente.Actualizaciones;

/// <summary>
/// Al aplicar una actualizacion de datos, la identificacion (tipo + numero) resultante ya pertenece a otra
/// persona de la misma institucion (viola el indice UNIQUE). El endpoint la traduce a 409 y deja la solicitud
/// aun en estado Solicitada para que RH la rechace o el funcionario la corrija.
/// </summary>
public sealed class IdentificacionDuplicadaException() : Exception("La identificacion ya pertenece a otra persona.");
