namespace Gente360.Dominio.Carrera;

/// <summary>Un renglon de la resolucion: el atestado reconocido con sus puntos, la norma que lo sustenta y su ventana de pago.</summary>
public sealed record LineaResolucionPdf(string Atestado, decimal Puntos, string Norma, DateOnly Rige, DateOnly UltimoDiaPago);

/// <summary>Contenido de la resolucion de una solicitud de carrera profesional que se firma (o se archiva).</summary>
public sealed record ResolucionCarreraPdfDatos(
    string Numero, string Institucion, string Persona, string Cedula, string TipoSolicitud, DateOnly FechaRecibo,
    decimal ValorPunto, decimal Proporcion, string Resolutor, DateOnly Fecha, IReadOnlyList<LineaResolucionPdf> Lineas);

/// <summary>Genera el PDF de la resolucion de carrera profesional (Inc 27, T19): detalla por atestado los puntos, la norma, el rige y el ultimo dia de pago.</summary>
public interface IGeneradorResolucionCarreraPdf
{
    byte[] Generar(ResolucionCarreraPdfDatos datos);
}
