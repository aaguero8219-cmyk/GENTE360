namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Seccion "Vapid" (Web Push). La clave privada NUNCA va en el repo: user-secrets o variable de entorno
/// (Vapid__ClavePrivada). Si falta la clave publica o la privada, el canal push se omite (no bloquea las
/// demas entregas). <see cref="Sujeto"/> es el "mailto:" o URL que exige el protocolo VAPID.
/// </summary>
public sealed class VapidOpciones
{
    public const string Seccion = "Vapid";

    public string ClavePublica { get; set; } = "";
    public string ClavePrivada { get; set; } = "";
    public string Sujeto { get; set; } = "";

    /// <summary>True solo si el par de claves y el sujeto estan presentes.</summary>
    public bool Configurado =>
        !string.IsNullOrWhiteSpace(ClavePublica)
        && !string.IsNullOrWhiteSpace(ClavePrivada)
        && !string.IsNullOrWhiteSpace(Sujeto);
}
