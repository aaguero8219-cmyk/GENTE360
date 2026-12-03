namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Seccion "Correo" (SMTP). El password NUNCA va en el repo: user-secrets o variable de entorno
/// (Correo__Password). Si <see cref="Host"/> queda vacio el canal de correo se omite (no bloquea las demas
/// entregas). <see cref="UrlBase"/> hace absoluto el enlace profundo de la notificacion dentro del correo.
/// </summary>
public sealed class CorreoOpciones
{
    public const string Seccion = "Correo";

    public string Host { get; set; } = "";
    public int Puerto { get; set; } = 587;
    public string Usuario { get; set; } = "";
    public string Password { get; set; } = "";
    public string Remitente { get; set; } = "";
    public bool UsarTls { get; set; } = true;

    /// <summary>Raiz del front (p.ej. https://gente360.example.cr) para construir el enlace absoluto. Opcional.</summary>
    public string UrlBase { get; set; } = "";
}
