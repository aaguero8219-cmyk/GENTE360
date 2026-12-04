namespace Gente360.Dominio.Constancias;

/// <summary>Solicitud del funcionario de una constancia OFICIAL que RH firma con tarjeta (RUBRICA).
/// Distinta de la constancia simple con QR del Inc 13.</summary>
public class SolicitudConstanciaOficial
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public TipoConstancia Tipo { get; set; }
    public EstadoConstanciaOficial Estado { get; set; } = EstadoConstanciaOficial.Solicitada;
    public long SolicitadaPor { get; set; }
    /// <summary>Usuario de RH que emitio (envio a firma) la constancia.</summary>
    public long? EmitidaPor { get; set; }
    public long? SolicitudFirmaId { get; set; }
    public long? DocumentoFirmadoId { get; set; }
    public DateTimeOffset FechaSolicitud { get; set; }
    public DateTimeOffset? FechaFirma { get; set; }
    public string? MotivoRechazo { get; set; }
}
