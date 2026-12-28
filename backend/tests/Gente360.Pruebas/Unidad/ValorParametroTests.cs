using System.Text.Json;
using Gente360.Dominio.Planillas.Parametros;

namespace Gente360.Pruebas.Unidad;

/// <summary>
/// Inc 28: valor de un parametro nacional. Los montos y tasas viajan como TEXTO con punto decimal (nunca numero JSON,
/// notacion cientifica ni coma). Tasa en [0, 1] con hasta 6 decimales; monto no negativo con hasta 2 decimales; tramos
/// ordenados, continuos, iniciados en 0 y solo el ultimo abierto.
/// </summary>
public sealed class ValorParametroTests
{
    private static (ValorParametro? Valor, string? Error) Crear(TipoParametro tipo, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var ok = ValorParametro.TryCrear(tipo, doc.RootElement, out var v, out var e);
        Assert.Equal(ok, v is not null);
        Assert.Equal(ok, e is null);
        return (v, e);
    }

    private static void Rechaza(TipoParametro tipo, string json) => Assert.NotNull(Crear(tipo, json).Error);

    [Theory]
    [InlineData("0.0550", "0.0550")]
    [InlineData("0", "0")]
    [InlineData("1", "1")]
    [InlineData("0.000001", "0.000001")]
    [InlineData("1.000000", "1.000000")]
    public void Tasa_entre_cero_y_uno_es_valida(string texto, string esperado)
    {
        var (v, _) = Crear(TipoParametro.Tasa, $"{{\"tasa\": \"{texto}\"}}");
        Assert.Equal(decimal.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture), v!.Tasa);
        Assert.Null(v.Monto);
        Assert.Null(v.Tramos);
    }

    [Theory]
    [InlineData("1.000001")]
    [InlineData("-0.01")]
    [InlineData("2")]
    [InlineData("0.0000001")] // 7 decimales: no cabe en numeric(9,6)
    public void Tasa_fuera_de_rango_o_de_escala_se_rechaza(string texto) =>
        Rechaza(TipoParametro.Tasa, $"{{\"tasa\": \"{texto}\"}}");

    [Theory]
    [InlineData("{\"tasa\": 0.05}")]          // numero JSON
    [InlineData("{\"tasa\": \"5e-2\"}")]      // notacion cientifica
    [InlineData("{\"tasa\": \"5E-2\"}")]
    [InlineData("{\"tasa\": \"0,05\"}")]      // coma decimal
    [InlineData("{\"tasa\": \"\"}")]
    [InlineData("{\"tasa\": \" 0.05\"}")]
    [InlineData("{\"tasa\": \"0.05 \"}")]       // espacio final
    [InlineData("{\"tasa\": \"0.05\\n\"}")]     // salto de linea final ($ lo aceptaria)
    [InlineData("{\"tasa\": \"\\n0.05\"}")]
    [InlineData("{\"tasa\": \"+0.05\"}")]
    [InlineData("{\"tasa\": \".05\"}")]
    [InlineData("{\"tasa\": \"0.\"}")]
    [InlineData("{\"tasa\": null}")]
    [InlineData("{}")]
    [InlineData("{\"monto\": \"0.05\"}")]     // clave de otro tipo
    [InlineData("{\"tasa\": \"0.05\", \"extra\": \"1\"}")]
    [InlineData("[\"0.05\"]")]
    [InlineData("\"0.05\"")]
    public void Tasa_con_forma_invalida_se_rechaza(string json) => Rechaza(TipoParametro.Tasa, json);

    [Theory]
    [InlineData("284730.00")]
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("9999999999999999.99")] // 16 enteros + 2 decimales: cabe en numeric(18,2)
    public void Monto_no_negativo_es_valido(string texto)
    {
        var (v, _) = Crear(TipoParametro.Monto, $"{{\"monto\": \"{texto}\"}}");
        Assert.Equal(decimal.Parse(texto, System.Globalization.CultureInfo.InvariantCulture), v!.Monto);
    }

    [Theory]
    [InlineData("{\"monto\": \"-1.00\"}")]
    [InlineData("{\"monto\": \"1.234\"}")]                 // 3 decimales
    [InlineData("{\"monto\": \"99999999999999999.00\"}")]  // 17 enteros
    [InlineData("{\"monto\": 1720}")]
    [InlineData("{\"monto\": \"1.72e3\"}")]
    [InlineData("{\"monto\": \"1720,00\"}")]
    [InlineData("{\"monto\": \"1,720.00\"}")]
    [InlineData("{\"monto\": \"1720.00\\n\"}")]
    [InlineData("{\"monto\": \"1720.00 \"}")]
    [InlineData("{\"tasa\": \"1720.00\"}")]
    public void Monto_invalido_se_rechaza(string json) => Rechaza(TipoParametro.Monto, json);

    private const string TramosValidos = """
        {"tramos": [
          {"desde": "0.00", "hasta": "923000.00", "tasa": "0"},
          {"desde": "923000.00", "hasta": "1354000.00", "tasa": "0.10"},
          {"desde": "1354000.00", "hasta": null, "tasa": "0.15"}
        ]}
        """;

    [Fact]
    public void Tramos_ordenados_continuos_desde_cero_y_ultimo_abierto_son_validos()
    {
        var (v, _) = Crear(TipoParametro.Tramos, TramosValidos);
        Assert.Equal(3, v!.Tramos!.Count);
        Assert.Equal(new TramoParametro(0m, 923000m, 0m), v.Tramos[0]);
        Assert.Equal(new TramoParametro(1354000m, null, 0.15m), v.Tramos[2]);
    }

    [Theory]
    [InlineData("{\"tramos\": []}")]
    [InlineData("{\"tramos\": [{\"desde\": \"1.00\", \"hasta\": null, \"tasa\": \"0.1\"}]}")]                                   // no inicia en 0
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": \"100.00\", \"tasa\": \"0.1\"}]}")]                                 // ultimo cerrado
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": null, \"tasa\": \"0\"}, {\"desde\": \"0\", \"hasta\": null, \"tasa\": \"0.1\"}]}")] // abierto en medio
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": \"100\", \"tasa\": \"0\"}, {\"desde\": \"101\", \"hasta\": null, \"tasa\": \"0.1\"}]}")] // hueco
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": \"100\", \"tasa\": \"0\"}, {\"desde\": \"90\", \"hasta\": null, \"tasa\": \"0.1\"}]}")]  // traslape
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": \"0\", \"tasa\": \"0\"}, {\"desde\": \"0\", \"hasta\": null, \"tasa\": \"0.1\"}]}")]     // hasta = desde
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": null, \"tasa\": \"1.5\"}]}")]                                     // tasa > 1
    [InlineData("{\"tramos\": [{\"desde\": 0, \"hasta\": null, \"tasa\": \"0.1\"}]}")]                                         // numero JSON
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": null, \"tasa\": \"1e-1\"}]}")]
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": null}]}")]                                                         // sin tasa
    [InlineData("{\"tramos\": [{\"desde\": \"0\", \"hasta\": null, \"tasa\": \"0.1\", \"x\": \"1\"}]}")]
    [InlineData("{\"tramos\": [{\"desde\": \"0.001\", \"hasta\": null, \"tasa\": \"0.1\"}]}")]                                  // 3 decimales
    [InlineData("{\"tramos\": null}")]
    public void Tramos_invalidos_se_rechazan(string json) => Rechaza(TipoParametro.Tramos, json);

    [Fact]
    public void Json_normalizado_conserva_texto_y_se_vuelve_a_leer()
    {
        var (v, _) = Crear(TipoParametro.Tramos, TramosValidos);
        var json = v!.ToJson();
        Assert.DoesNotContain("e", json.Replace("desde", "").Replace("hasta", "").Replace("tramos", "").Replace("tasa", ""), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"923000.00\"", json);
        var otra = ValorParametro.Leer(TipoParametro.Tramos, json);
        Assert.Equal(v.Tramos, otra.Tramos);

        var tasa = ValorParametro.Leer(TipoParametro.Tasa, "{\"tasa\": \"0.0550\"}");
        Assert.Equal("{\"tasa\":\"0.0550\"}", tasa.ToJson());
        Assert.Throws<FormatException>(() => ValorParametro.Leer(TipoParametro.Tasa, "{\"tasa\": 0.05}"));
    }
}
