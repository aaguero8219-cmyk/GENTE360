namespace Gente360.Dominio.Asistencia;

/// <summary>Sitio de trabajo con centro (latitud/longitud) y radio en metros, para la geocerca blanda de las marcas.</summary>
public class SitioTrabajo
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public double Latitud { get; set; }
    public double Longitud { get; set; }
    public int RadioMetros { get; set; }
    public bool Activo { get; set; } = true;
}
