namespace Gente360.Dominio.Seguridad;

/// <summary>Entrada de auditoria. Solo insercion: el rol de app no tiene UPDATE/DELETE sobre la tabla.</summary>
public class Bitacora
{
    public long Id { get; set; }
    public long? InstitucionId { get; set; }
    public long? UsuarioId { get; set; }
    public string Accion { get; set; } = "";
    public string Entidad { get; set; } = "";
    public string? EntidadId { get; set; }
    public string? ValorAnterior { get; set; }
    /// <summary>Valor posterior al cambio (cuando el llamador lo registra en la misma transaccion).</summary>
    public string? ValorNuevo { get; set; }
    public DateTimeOffset Fecha { get; set; }
}
