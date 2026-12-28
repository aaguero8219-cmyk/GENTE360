namespace Gente360.Dominio.ManualPuestos;

/// <summary>
/// Entrada INMUTABLE del historial del Manual de Puestos (RQ 08-08): una por aprobacion de una version.
/// Solo se inserta (el rol de la app no tiene UPDATE ni DELETE sobre la tabla). El detalle son solo los campos modificados.
/// </summary>
public class HistorialManualPuesto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long ClasePuestoId { get; set; }
    /// <summary>Numero de version de la descripcion aprobada.</summary>
    public int Numero { get; set; }
    public long DescripcionPuestoId { get; set; }
    public DateTimeOffset Fecha { get; set; }
    public long UsuarioId { get; set; }
    public string Accion { get; set; } = "Aprobada";
    public List<CambioHistorialManualPuesto> Cambios { get; set; } = [];
}

/// <summary>Un campo que cambio respecto de la version reemplazada (anterior null = campo nuevo / sin version previa).</summary>
public class CambioHistorialManualPuesto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long HistorialId { get; set; }
    public string Campo { get; set; } = "";
    public string? ValorAnterior { get; set; }
    public string? ValorNuevo { get; set; }
}
