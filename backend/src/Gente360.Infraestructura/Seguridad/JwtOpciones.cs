namespace Gente360.Infraestructura.Seguridad;

/// <summary>Seccion "Jwt". El secreto va en user-secrets / variable de entorno (Jwt__Secreto); nunca en el repo.</summary>
public sealed class JwtOpciones
{
    public const string Seccion = "Jwt";
    public const int LongitudMinimaSecreto = 32;

    public string Secreto { get; set; } = "";
    public string Emisor { get; set; } = "gente360";
    public string Audiencia { get; set; } = "gente360-api";
    /// <summary>Audiencia exclusiva del reto MFA: el reto no sirve como JWT de acceso ni al reves.</summary>
    public string AudienciaMfa { get; set; } = "gente360-mfa";
    public int MinutosVigencia { get; set; } = 60;
    public int MinutosVigenciaReto { get; set; } = 5;

    public byte[] ClaveBytes()
    {
        if (string.IsNullOrWhiteSpace(Secreto) || Secreto.Length < LongitudMinimaSecreto)
            throw new InvalidOperationException(
                $"Jwt:Secreto no configurado o demasiado corto (minimo {LongitudMinimaSecreto} caracteres). Use user-secrets o la variable Jwt__Secreto.");
        return System.Text.Encoding.UTF8.GetBytes(Secreto);
    }
}
