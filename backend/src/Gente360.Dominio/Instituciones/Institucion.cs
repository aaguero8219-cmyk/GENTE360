namespace Gente360.Dominio.Instituciones;

public enum TipoInstitucion { Publico, Privado }

/// <summary>Institucion (tenant). Tabla GLOBAL: sin institucion_id y sin RLS.</summary>
public class Institucion
{
    public long Id { get; set; }
    /// <summary>Slug unico opcional usado para resolver la institucion en el login.</summary>
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = "";
    public TipoInstitucion Tipo { get; set; }
    public string PaqueteNormativo { get; set; } = "";
    public string TerminologiaJson { get; set; } = "{}";
    public string MarcaJson { get; set; } = "{}";
    public string ModulosJson { get; set; } = "[]";
}
