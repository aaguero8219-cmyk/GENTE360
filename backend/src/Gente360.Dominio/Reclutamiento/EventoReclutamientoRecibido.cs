namespace Gente360.Dominio.Reclutamiento;

/// <summary>Aviso (webhook) de RS ya recibido; deduplicacion por (institucion, evento).</summary>
public class EventoReclutamientoRecibido
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string EventoId { get; set; } = "";
    public DateTimeOffset Recibido { get; set; }
}
