namespace Gente360.Dominio.Expediente.AccionesPersonal;

public class TipoAccionPersonal
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public string Codigo { get; set; } = "";
    public ClaseMovimiento Clase { get; set; }
    public long TipoAprobacionId { get; set; }
    public bool Activo { get; set; } = true;
}
