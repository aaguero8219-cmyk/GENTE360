namespace Gente360.Dominio.Firma;

/// <summary>
/// Opciones de la integracion con RUBRICA (firma digital). Seccion <c>Rubrica</c>. La clave de API y el secreto de avisos
/// NUNCA van en el repo: user-secrets o variables de entorno. Con <see cref="Habilitado"/> en false no se registra nada.
/// </summary>
public sealed class RubricaOpciones
{
    public const string Seccion = "Rubrica";

    public bool Habilitado { get; set; }

    /// <summary>Base de la API de RUBRICA (p. ej. https://rubrica.ifam.go.cr).</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>Clave de API del sistema integrado; viaja en la cabecera X-Api-Key.</summary>
    public string ClaveApi { get; set; } = "";

    /// <summary>Secreto compartido con que RUBRICA firma los avisos (webhook) hacia GENTE360.</summary>
    public string SecretoAvisos { get; set; } = "";

    /// <summary>Base de la URL a la que RUBRICA devuelve a la persona tras firmar.</summary>
    public string UrlRetornoBase { get; set; } = "";

    /// <summary>Codigo con que este sistema esta dado de alta en RUBRICA.</summary>
    public string CodigoSistema { get; set; } = "";
}
