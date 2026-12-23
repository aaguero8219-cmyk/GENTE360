namespace Gente360.Dominio.Reclutamiento;

/// <summary>
/// Opciones de la integracion con Reclutamiento y Seleccion (RS). Seccion <c>Reclutamiento</c>. La llave y el secreto del
/// webhook NUNCA van en el repo: user-secrets o variables de entorno. Con <see cref="Habilitado"/> en false no se registra
/// el cliente saliente.
/// </summary>
public sealed class ReclutamientoOpciones
{
    public const string Seccion = "Reclutamiento";

    public bool Habilitado { get; set; }

    /// <summary>Base de la API de RS (p. ej. https://rs.ejemplo.cr).</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>Llave de API del sistema integrado.</summary>
    public string Llave { get; set; } = "";

    /// <summary>Secreto compartido con que RS firma los avisos (webhook) hacia GENTE360.</summary>
    public string SecretoWebhook { get; set; } = "";

    /// <summary>Institucion de esta instalacion de RS. Los avisos no nombran la institucion: el secreto identifica la instalacion, asi que se fija por configuracion (nunca por el cuerpo).</summary>
    public long InstitucionId { get; set; }

    /// <summary>Id de cliente de Cloudflare Access (service token), si RS esta detras de Access.</summary>
    public string? CfAccessClientId { get; set; }

    /// <summary>Secreto de cliente de Cloudflare Access (service token), si RS esta detras de Access.</summary>
    public string? CfAccessClientSecret { get; set; }
}
