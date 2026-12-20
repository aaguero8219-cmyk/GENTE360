namespace Gente360.Dominio.Seguridad;

/// <summary>Metodo de reautenticacion exigido en las aprobaciones.</summary>
public enum ModoStepUp
{
    /// <summary>Solo clave.</summary>
    Clave,
    /// <summary>Clave o codigo TOTP.</summary>
    ClaveOTotp,
}

/// <summary>Configuracion de step-up de aprobaciones por institucion (una fila por institucion).</summary>
public class ParametrosStepUp
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public ModoStepUp Modo { get; set; } = ModoStepUp.Clave;
}
