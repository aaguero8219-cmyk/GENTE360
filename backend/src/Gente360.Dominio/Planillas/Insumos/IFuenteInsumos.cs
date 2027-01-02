using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gente360.Dominio.Catalogos;

namespace Gente360.Dominio.Planillas.Insumos;

/// <summary>
/// Nombramiento vigente a una fecha con lo que planilla necesita de Gente 360 (Inc 33). El monto de la plaza es el del
/// ultimo movimiento de la plaza a la fecha (<see cref="MontoDesdeHistorial"/> = true) o, si la plaza no tiene movimientos,
/// el de la plaza misma (R2). En JSON el monto viaja como texto con punto decimal.
/// </summary>
public sealed record NombramientoInsumo(long PersonaId, string Nombre, string Identificacion, long NombramientoId, string Puesto, long? PlazaId,
    string? NumeroPlaza, long? CategoriaSalarialId, TipoCategoriaSalarial? TipoCategoria,
    [property: JsonConverter(typeof(MontoTextoJson))] decimal? MontoBasePlaza, bool MontoDesdeHistorial, long? JornadaId, DateOnly VigenciaDesde,
    DateOnly? VigenciaHasta);

/// <summary>
/// Lectura (solo lectura, contexto de Gente 360) de las personas con nombramiento vigente a una fecha. Una fila por
/// nombramiento: un titular ausente y su sustituto son dos filas independientes (R3).
/// </summary>
public interface IFuenteInsumos
{
    Task<IReadOnlyList<NombramientoInsumo>> NombramientosVigentesAsync(long inst, DateOnly fecha, CancellationToken ct);

    /// <summary>
    /// Todo nombramiento cuya vigencia [VigenciaDesde, VigenciaHasta) toca algun dia de [desde, hasta] (inclusivo), por rango y sin
    /// muestreo: uno de dos dias dentro del periodo tambien sale (Inc 35). Mismos datos que <see cref="NombramientosVigentesAsync"/>;
    /// el monto de la plaza se lee al ultimo dia del rango.
    /// </summary>
    Task<IReadOnlyList<NombramientoInsumo>> NombramientosEnRangoAsync(long inst, DateOnly desde, DateOnly hasta, CancellationToken ct);
}

/// <summary>Monto opcional como texto con punto decimal y dos decimales (patron de montos de planilla, Inc 28).</summary>
public sealed class MontoTextoJson : JsonConverter<decimal?>
{
    public override bool HandleNull => true;

    public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String => decimal.Parse(reader.GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture),
        _ => reader.GetDecimal(),
    };

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
    {
        if (value is { } v) writer.WriteStringValue(v.ToString("0.00", CultureInfo.InvariantCulture));
        else writer.WriteNullValue();
    }
}
