namespace Gente360.Infraestructura.Constancias;

/// <summary>
/// Opciones de constancias. <see cref="UrlVerificacionBase"/> es el prefijo de la pagina publica de verificacion
/// a la que apunta el QR (y el enlace impreso): la URL completa es <c>UrlVerificacionBase + codigo</c>. Sin secretos.
/// </summary>
public sealed class ConstanciasOpciones
{
    public const string Seccion = "Constancias";

    /// <summary>Base de la URL de verificacion publica (incluye la barra final). Default: el front en desarrollo.</summary>
    public string UrlVerificacionBase { get; set; } = "http://localhost:4200/verificar/";
}
