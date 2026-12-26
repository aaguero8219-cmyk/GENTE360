namespace Gente360.Dominio.Carrera;

/// <summary>
/// Reconocimiento de puntos de carrera profesional con ventana de vigencia (Inc 27). Agregado con estado: los hechos
/// resueltos (Puntos, Rige, ReglaAplicadaId, ValorPuntoSnapshot) son inmutables una vez creado; solo el cierre
/// (Estado, CausaCierre, UltimoDiaPago) cambia. Los migrados/de otra institucion no tienen solicitud ni atestado local.
/// </summary>
public class ReconocimientoCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long? SolicitudId { get; set; }
    public long PersonaId { get; set; }
    public string? AtestadoTipo { get; set; }
    public long? AtestadoId { get; set; }
    public OrigenReconocimiento Origen { get; set; }
    public string? ReferenciaAtestadoExterno { get; set; }
    public decimal Puntos { get; set; }
    public DateOnly Rige { get; set; }
    public DateOnly? UltimoDiaPago { get; set; }
    public bool SinVencimiento { get; set; }
    public long ReglaAplicadaId { get; set; }
    public decimal ValorPuntoSnapshot { get; set; }
    public EstadoReconocimiento Estado { get; set; } = EstadoReconocimiento.Vigente;
    public CausaCierre? CausaCierre { get; set; }
    public string? NormaSustento { get; set; }
    public long? DocumentoSustentoId { get; set; }
    /// <summary>
    /// Marca "sin vencimiento" pendiente de revision manual por una interrupcion local de la relacion de empleo: no se aplica
    /// sola (SinVencimiento sigue en false). Es un indicador aparte para no ampliar EstadoReconocimiento.
    /// </summary>
    public bool SinVencimientoEnRevision { get; set; }
}
