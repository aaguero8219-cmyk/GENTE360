namespace Gente360.Dominio.Planillas.Configuracion;

/// <summary>Valores iniciales que el paquete propone para un tipo de institucion (nunca quedan validados por si solos).</summary>
public sealed record PropuestaInicial(int AguinaldoMesInicio);

/// <summary>
/// Paquete institucional: SOLO PROPONE valores iniciales segun el tipo de institucion; la institucion debe validarlos
/// (quedan en pendientes mientras tanto). Unico valor propuesto por el plan: el mes de inicio del periodo de aguinaldo
/// (Gobierno central desde noviembre; autonomas, semiautonomas y municipalidades desde diciembre). No propone montos,
/// tasas ni frecuencia de pago.
/// </summary>
public static class PaqueteInstitucional
{
    public const int Noviembre = 11;
    public const int Diciembre = 12;

    public static PropuestaInicial Proponer(TipoInstitucionPublica tipo) =>
        new(tipo == TipoInstitucionPublica.GobiernoCentral ? Noviembre : Diciembre);
}
