namespace Gente360.Dominio.Expediente;

public static class TipoDocumentoIngreso
{
    public const string HojaDelincuencia = "hoja_delincuencia";
    public const string DictamenMedico = "dictamen_medico";
    public const string Juramentacion = "juramentacion";
    public const string DeclaracionNoParentesco = "declaracion_no_parentesco";
    public const string ConsentimientoDatos = "consentimiento_datos";

    public static readonly IReadOnlyList<string> Validos =
        [HojaDelincuencia, DictamenMedico, Juramentacion, DeclaracionNoParentesco, ConsentimientoDatos];
}

public static class EstadoDocumentoIngreso
{
    public const string Registrado = "registrado";
    public const string Anulado = "anulado";

    public static readonly IReadOnlyList<string> Validos = [Registrado, Anulado];
}
