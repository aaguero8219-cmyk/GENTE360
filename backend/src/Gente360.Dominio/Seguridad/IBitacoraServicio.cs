namespace Gente360.Dominio.Seguridad;

public interface IBitacoraServicio
{
    /// <summary>Inserta una entrada de bitacora (quien = usuario actual, institucion = la del contexto).</summary>
    Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior = null,
        CancellationToken ct = default);

    /// <summary>Inserta una entrada con el valor anterior Y el valor nuevo del cambio (auditoria antes/despues).</summary>
    Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior, string? valorNuevo,
        CancellationToken ct = default);
}

/// <summary>Usuario autenticado de la peticion actual (null = sin usuario / sistema).</summary>
public interface IContextoUsuario
{
    long? UsuarioId { get; }
}
