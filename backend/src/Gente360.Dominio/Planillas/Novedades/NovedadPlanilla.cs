namespace Gente360.Dominio.Planillas.Novedades;

/// <summary>
/// Novedad que la planilla debe considerar (tabla planilla.novedad_planilla, RLS aislamiento_institucion). Las sincronizadas
/// de Gente 360 se identifican por (origen, origen_id, version) y una huella SHA-256 de sus datos: misma huella no se repite;
/// huella distinta crea la version siguiente y la anterior pasa a Sustituida (R13). Las manuales llevan concepto de pago
/// general y monto o cantidad (nunca ambos), y las resuelve otra persona (R6). Nada se borra: se anula con fecha.
/// </summary>
public class NovedadPlanilla
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public OrigenNovedad Origen { get; set; }

    /// <summary>Id de la fila origen en texto (nombramiento, cese o novedad de carrera); en las manuales, un identificador propio.</summary>
    public string OrigenId { get; set; } = "";

    public int Version { get; set; }

    /// <summary>SHA-256 hex de los datos que importan de la fila origen; vacia si la fila no se pudo armar.</summary>
    public string Huella { get; set; } = "";

    public TipoNovedadPlanilla Tipo { get; set; }
    public DateOnly FechaRige { get; set; }

    /// <summary>Datos de la fila origen (jsonb). Nunca lleva montos de carrera.</summary>
    public string DetalleJson { get; set; } = "{}";

    public long? ConceptoId { get; set; }
    public decimal? Monto { get; set; }
    public decimal? Cantidad { get; set; }
    public EstadoNovedad Estado { get; set; }
    public string? Mensaje { get; set; }
    public long? RegistradoPor { get; set; }
    public DateTimeOffset RegistradoEn { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
    public DateTimeOffset? AnuladaEn { get; set; }

    /// <summary>Usuario que anulo (va junto con AnuladaEn; nunca uno de la misma persona de la novedad).</summary>
    public long? AnuladaPor { get; set; }
}
