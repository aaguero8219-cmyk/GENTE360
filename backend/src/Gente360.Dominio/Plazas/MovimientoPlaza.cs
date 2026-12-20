using Gente360.Dominio.Expediente;

namespace Gente360.Dominio.Plazas;

public class MovimientoPlaza
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PlazaId { get; set; }
    public TipoMovimientoPlaza Tipo { get; set; }
    public DateOnly Fecha { get; set; }
    public string Justificacion { get; set; } = "";
    public long? UnidadId { get; set; }
    public string Clase { get; set; } = "";
    public string Jornada { get; set; } = "";
    public Condicion Condicion { get; set; }
    public string? CategoriaSalarial { get; set; }
    public decimal? MontoBase { get; set; }
    public string? Partida { get; set; }
    public long? ClaseDePuestoId { get; set; }
    public long? EspecialidadId { get; set; }
    public long? CategoriaSalarialId { get; set; }
    public string? Programa { get; set; }
    public string? Subprograma { get; set; }
    public string? Actividad { get; set; }
    public string? Subpartida { get; set; }
    public string? FuenteFinanciamiento { get; set; }
    public EstadoPlaza Estado { get; set; }
    public long? RegistradoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
