namespace Gente360.Dominio.Expediente.Actualizaciones;

public sealed record ContactoEmergencia(string Nombre, string Parentesco, string Telefono);

public sealed record Beneficiario(string Nombre, string Identificacion, string Parentesco, decimal Porcentaje);

public sealed record DependienteDatos(string Nombre, string TipoIdentificacion, string NumeroIdentificacion, string Parentesco,
    DateOnly? FechaNacimiento, bool EsCargaFamiliar, bool TieneDiscapacidad);

/// <summary>Cambios solicitados; todos opcionales: null = "no cambia".</summary>
public sealed record CambiosDatos(
    string? Nombre, string? PrimerApellido, string? SegundoApellido, DateOnly? FechaNacimiento,
    string? TipoIdentificacion, string? NumeroIdentificacion,
    IReadOnlyList<ContactoEmergencia>? ContactosEmergencia, IReadOnlyList<Beneficiario>? Beneficiarios,
    string? EstadoCivil = null, string? Nacionalidad = null, string? Sexo = null,
    IReadOnlyList<DependienteDatos>? Dependientes = null)
{
    /// <summary>true si no hay beneficiarios en el cambio o su porcentaje suma como maximo 100.</summary>
    public bool PorcentajesBeneficiariosValidos() =>
        Beneficiarios is null || Beneficiarios.Sum(b => b.Porcentaje) <= 100m;
}
