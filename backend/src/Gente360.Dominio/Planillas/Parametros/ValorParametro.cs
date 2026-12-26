using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gente360.Dominio.Planillas.Parametros;

/// <summary>Un tramo [Desde, Hasta) con su tasa; Hasta null = tramo abierto (solo el ultimo).</summary>
public sealed record TramoParametro(decimal Desde, decimal? Hasta, decimal Tasa);

/// <summary>
/// Valor validado de un parametro nacional. Forma JSON por tipo:
/// <list type="bullet">
/// <item><c>Tasa</c>: <c>{"tasa": "0.0550"}</c>, en [0, 1] con hasta 6 decimales (numeric(9,6)).</item>
/// <item><c>Monto</c>: <c>{"monto": "1720.00"}</c>, no negativo, hasta 16 enteros y 2 decimales (numeric(18,2)).</item>
/// <item><c>Tramos</c>: <c>{"tramos": [{"desde": "0.00", "hasta": "923000.00", "tasa": "0"}, ...]}</c>: no vacio,
/// el primero inicia en 0, cada uno con hasta &gt; desde, continuos (desde = hasta anterior), y solo el ultimo abierto.</item>
/// </list>
/// Las cifras viajan SIEMPRE como texto con punto decimal: se rechazan numeros JSON (que pasarian por double), notacion
/// cientifica, coma decimal, signos explicitos y espacios. No se admiten claves de mas. Nunca usa double.
/// </summary>
public sealed partial class ValorParametro
{
    private const int DecimalesTasa = 6;
    private const int DecimalesMonto = 2;
    private const int EnterosMonto = 16;

    public TipoParametro Tipo { get; }
    public decimal? Tasa { get; }
    public decimal? Monto { get; }
    public IReadOnlyList<TramoParametro>? Tramos { get; }

    private ValorParametro(TipoParametro tipo, decimal? tasa, decimal? monto, IReadOnlyList<TramoParametro>? tramos)
    {
        Tipo = tipo;
        Tasa = tasa;
        Monto = monto;
        Tramos = tramos;
    }

    [GeneratedRegex(@"\A-?[0-9]+(\.[0-9]+)?\z", RegexOptions.CultureInvariant)] // \A/\z: $ tambien aceptaria un \n final
    private static partial Regex Cifra();

    /// <summary>Valida <paramref name="valor"/> para el tipo; devuelve false con un mensaje (sin el valor) si no cumple.</summary>
    public static bool TryCrear(TipoParametro tipo, JsonElement valor, out ValorParametro? resultado, out string? error)
    {
        resultado = null;
        error = tipo switch
        {
            TipoParametro.Tasa => LeerUnico(valor, "tasa", out var t) ?? LeerTasa(t, "tasa", out var tasa)
                ?? Hecho(new ValorParametro(tipo, tasa, null, null), out resultado),
            TipoParametro.Monto => LeerUnico(valor, "monto", out var m) ?? LeerMonto(m, "monto", out var monto)
                ?? Hecho(new ValorParametro(tipo, null, monto, null), out resultado),
            TipoParametro.Tramos => LeerUnico(valor, "tramos", out var l) ?? LeerTramos(l, out var tramos)
                ?? Hecho(new ValorParametro(tipo, null, null, tramos), out resultado),
            _ => "Tipo de par\u00e1metro desconocido.",
        };
        if (error is not null) resultado = null;
        return error is null;
    }

    /// <summary>Lee un valor ya guardado; lanza <see cref="FormatException"/> si no es valido para el tipo.</summary>
    public static ValorParametro Leer(TipoParametro tipo, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (TryCrear(tipo, doc.RootElement, out var v, out var e)) return v!;
            throw new FormatException(e);
        }
        catch (JsonException ex)
        {
            throw new FormatException("El valor guardado no es JSON v\u00e1lido.", ex);
        }
    }

    /// <summary>JSON canonico (texto con punto decimal, escala original), apto para jsonb.</summary>
    public string ToJson()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            switch (Tipo)
            {
                case TipoParametro.Tasa:
                    w.WriteString("tasa", Texto(Tasa!.Value));
                    break;
                case TipoParametro.Monto:
                    w.WriteString("monto", Texto(Monto!.Value));
                    break;
                case TipoParametro.Tramos:
                    w.WriteStartArray("tramos");
                    foreach (var t in Tramos!)
                    {
                        w.WriteStartObject();
                        w.WriteString("desde", Texto(t.Desde));
                        if (t.Hasta is decimal h) w.WriteString("hasta", Texto(h));
                        else w.WriteNull("hasta");
                        w.WriteString("tasa", Texto(t.Tasa));
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    break;
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string Texto(decimal d) => d.ToString(CultureInfo.InvariantCulture);

    private static string? Hecho(ValorParametro v, out ValorParametro? resultado)
    {
        resultado = v;
        return null;
    }

    /// <summary>El valor debe ser un objeto con EXACTAMENTE la clave indicada.</summary>
    private static string? LeerUnico(JsonElement valor, string clave, out JsonElement contenido)
    {
        contenido = default;
        if (valor.ValueKind != JsonValueKind.Object) return $"El valor debe ser un objeto con la clave \"{clave}\".";
        var props = valor.EnumerateObject().ToList();
        if (props.Count != 1 || props[0].Name != clave) return $"El valor debe tener solo la clave \"{clave}\".";
        contenido = props[0].Value;
        return null;
    }

    /// <summary>Cifra como texto: digitos con punto decimal opcional; devuelve el decimal y su cantidad de decimales.</summary>
    private static string? Cifra(JsonElement e, string campo, out decimal valor, out int decimales, out int enteros)
    {
        valor = 0;
        decimales = 0;
        enteros = 0;
        if (e.ValueKind != JsonValueKind.String)
            return $"\"{campo}\" debe ser texto con punto decimal (no n\u00famero JSON).";
        var s = e.GetString()!;
        if (!Cifra().IsMatch(s))
            return $"\"{campo}\" debe usar solo d\u00edgitos y punto decimal (sin coma ni notaci\u00f3n cient\u00edfica).";
        var sinSigno = s.TrimStart('-');
        var punto = sinSigno.IndexOf('.');
        decimales = punto < 0 ? 0 : sinSigno.Length - punto - 1;
        enteros = (punto < 0 ? sinSigno : sinSigno[..punto]).TrimStart('0').Length;
        if (enteros > 20 || decimales > 20) return $"\"{campo}\" tiene demasiados d\u00edgitos.";
        valor = decimal.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return null;
    }

    private static string? LeerTasa(JsonElement e, string campo, out decimal tasa)
    {
        var err = Cifra(e, campo, out tasa, out var dec, out _);
        if (err is not null) return err;
        if (dec > DecimalesTasa) return $"\"{campo}\" admite hasta {DecimalesTasa} decimales.";
        if (tasa < 0m || tasa > 1m) return $"\"{campo}\" debe estar entre 0 y 1.";
        return null;
    }

    private static string? LeerMonto(JsonElement e, string campo, out decimal monto)
    {
        var err = Cifra(e, campo, out monto, out var dec, out var ent);
        if (err is not null) return err;
        if (dec > DecimalesMonto) return $"\"{campo}\" admite hasta {DecimalesMonto} decimales.";
        if (ent > EnterosMonto) return $"\"{campo}\" excede el m\u00e1ximo de {EnterosMonto} d\u00edgitos enteros.";
        if (monto < 0m) return $"\"{campo}\" no puede ser negativo.";
        return null;
    }

    private static string? LeerTramos(JsonElement lista, out IReadOnlyList<TramoParametro>? tramos)
    {
        tramos = null;
        if (lista.ValueKind != JsonValueKind.Array) return "\"tramos\" debe ser una lista.";
        var r = new List<TramoParametro>();
        var i = 0;
        foreach (var t in lista.EnumerateArray())
        {
            var nombre = $"tramos[{i}]";
            if (t.ValueKind != JsonValueKind.Object) return $"{nombre} debe ser un objeto.";
            var props = t.EnumerateObject().Select(p => p.Name).ToList();
            if (props.Count != 3 || !props.Contains("desde") || !props.Contains("hasta") || !props.Contains("tasa"))
                return $"{nombre} debe tener solo \"desde\", \"hasta\" y \"tasa\".";
            var err = LeerMonto(t.GetProperty("desde"), nombre + ".desde", out var desde);
            if (err is not null) return err;
            decimal? hasta = null;
            var h = t.GetProperty("hasta");
            if (h.ValueKind != JsonValueKind.Null)
            {
                err = LeerMonto(h, nombre + ".hasta", out var hv);
                if (err is not null) return err;
                if (hv <= desde) return $"{nombre}: \"hasta\" debe ser mayor que \"desde\".";
                hasta = hv;
            }
            err = LeerTasa(t.GetProperty("tasa"), nombre + ".tasa", out var tasa);
            if (err is not null) return err;

            if (i == 0 && desde != 0m) return "El primer tramo debe iniciar en 0.";
            if (i > 0)
            {
                var previo = r[^1];
                if (previo.Hasta is null) return "Solo el \u00faltimo tramo puede quedar abierto.";
                if (desde != previo.Hasta) return $"{nombre} debe iniciar donde termina el tramo anterior (continuos, sin huecos ni traslapes).";
            }
            r.Add(new TramoParametro(desde, hasta, tasa));
            i++;
        }
        if (r.Count == 0) return "Debe haber al menos un tramo.";
        if (r[^1].Hasta is not null) return "El \u00faltimo tramo debe quedar abierto (\"hasta\": null).";
        tramos = r;
        return null;
    }
}
