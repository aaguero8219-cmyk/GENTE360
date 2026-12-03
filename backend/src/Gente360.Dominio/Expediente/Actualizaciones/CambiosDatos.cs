namespace Gente360.Dominio.Expediente.Actualizaciones;

public sealed record ContactoEmergencia(string Nombre, string Parentesco, string Telefono);

public sealed record Beneficiario(string Nombre, string Identificacion, string Parentesco, decimal Porcentaje);

/// <summary>Cambios solicitados; todos opcionales: null = "no cambia".</summary>
public sealed record CambiosDatos(
    string? Nombre, string? PrimerApellido, string? SegundoApellido, DateOnly? FechaNacimiento,
    string? TipoIdentificacion, string? NumeroIdentificacion,
    IReadOnlyList<ContactoEmergencia>? ContactosEmergencia, IReadOnlyList<Beneficiario>? Beneficiarios)
{
    /// <summary>true si no hay beneficiarios en el cambio o su porcentaje suma como maximo 100.</summary>
    public bool PorcentajesBeneficiariosValidos() =>
        Beneficiarios is null || Beneficiarios.Sum(b => b.Porcentaje) <= 100m;
}
