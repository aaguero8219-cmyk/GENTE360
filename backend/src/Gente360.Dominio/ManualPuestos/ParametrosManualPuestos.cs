namespace Gente360.Dominio.ManualPuestos;

/// <summary>Parametros del Manual de Puestos por institucion (RQ 08-01): la persona aprobadora configurada. Uno por institucion (RLS).</summary>
public class ParametrosManualPuestos
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaAprobadoraId { get; set; }
}
