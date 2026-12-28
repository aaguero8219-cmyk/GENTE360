namespace Gente360.Dominio.Constancias;

/// <summary>Linea de un reconocimiento en la constancia de carrera: SOLO puntos y fechas (nunca montos ni valor del punto).</summary>
public sealed record LineaConstanciaCarrera(string Tipo, decimal Puntos, DateOnly Rige, DateOnly? UltimoDiaPago, bool SinVencimiento, string Estado);

/// <summary>Reconocimientos de un lado del corte de la Ley 9635 con su total de puntos.</summary>
public sealed record BloqueConstanciaCarrera(decimal TotalPuntos, IReadOnlyList<LineaConstanciaCarrera> Lineas);

/// <summary>
/// Modelo plano de la constancia de puntos de carrera profesional (Inc 27, HU-CAR-28). Separa los puntos con Rige anterior
/// al corte de la Ley 9635 (<see cref="Pre"/>) de los de Rige igual o posterior (<see cref="Post"/>). Sin montos.
/// </summary>
public sealed record DatosConstanciaCarrera(
    string InstitucionNombre,
    string PersonaNombreCompleto,
    string TipoIdentificacion,
    string NumeroIdentificacion,
    DateOnly FechaCorteLey9635,
    BloqueConstanciaCarrera Pre,
    BloqueConstanciaCarrera Post,
    string Numero,
    string Codigo,
    DateOnly FechaEmision,
    string UrlVerificacion);

/// <summary>Genera el PDF de la constancia de puntos de carrera (QuestPDF; la implementacion vive fuera del dominio).</summary>
public interface IGeneradorConstanciaCarreraPdf
{
    byte[] Generar(DatosConstanciaCarrera datos);
}
