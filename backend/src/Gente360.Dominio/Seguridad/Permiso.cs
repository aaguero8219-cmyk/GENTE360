namespace Gente360.Dominio.Seguridad;

/// <summary>Catalogo GLOBAL de permisos (sin institucion_id, sin RLS), identificado por recurso.accion.</summary>
public class Permiso
{
    public long Id { get; set; }
    public string Recurso { get; set; } = "";
    public string Accion { get; set; } = "";
    public string Clave => $"{Recurso}.{Accion}";
}
