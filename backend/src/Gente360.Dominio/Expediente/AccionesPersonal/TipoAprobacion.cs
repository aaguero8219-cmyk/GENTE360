namespace Gente360.Dominio.Expediente.AccionesPersonal;

/// <summary>Cadena de aprobacion configurable (ordenada) reutilizable por varios tipos de accion.</summary>
public class TipoAprobacion
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public bool Activo { get; set; } = true;
}
