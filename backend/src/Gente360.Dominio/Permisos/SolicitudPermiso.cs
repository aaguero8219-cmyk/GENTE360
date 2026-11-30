namespace Gente360.Dominio.Permisos;

public class SolicitudPermiso
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public long TipoPermisoId { get; set; }
    // Tipo-dias
    public DateOnly? FechaDesde { get; set; }
    public DateOnly? FechaHasta { get; set; }
    // Tipo-horas
    public DateOnly? Fecha { get; set; }
    public TimeOnly? HoraInicio { get; set; }
    public TimeOnly? HoraFin { get; set; }
    /// <summary>Dias habiles (tipo-dias) u horas decimales (tipo-horas); es lo que reserva/consume.</summary>
    public decimal Cantidad { get; set; }
    public string? Justificacion { get; set; }
    public EstadoSolicitudPermiso Estado { get; set; } = EstadoSolicitudPermiso.Solicitada;
    public long SolicitadoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    public string? MotivoResolucion { get; set; }
    /// <summary>Periodo no computable generado al aprobar (para revertirlo al cancelar).</summary>
    public long? PeriodoNoComputableId { get; set; }
}
