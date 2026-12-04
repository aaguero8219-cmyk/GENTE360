namespace Gente360.Dominio.Expediente.AccionesPersonal;

/// <summary>Un firmante de la cadena (rol y nombre) que se rotula en el area de firmas de la resolucion.</summary>
public sealed record FirmanteResolucion(string Rol, string Nombre);

/// <summary>Modelo plano de la resolucion de accion de personal (el dominio no depende de QuestPDF).</summary>
public sealed record DatosResolucion(
    string InstitucionNombre,
    string NumeroAccion,
    string PersonaNombreCompleto,
    string? PuestoDestino,
    string? ClaseDestino,
    string? UnidadDestino,
    string TipoAccion,
    DateOnly FechaEfectiva,
    DateOnly? VigenciaHasta,
    string? Justificacion,
    IReadOnlyList<FirmanteResolucion> Firmantes);

/// <summary>Genera el PDF de la resolucion de accion de personal que la cadena firma via RUBRICA.</summary>
public interface IGeneradorResolucionAccionPdf
{
    byte[] Generar(DatosResolucion datos);
}
