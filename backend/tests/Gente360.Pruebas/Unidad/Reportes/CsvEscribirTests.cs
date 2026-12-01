using Gente360.Dominio.Reportes;

namespace Gente360.Pruebas.Unidad.Reportes;

public class CsvEscribirTests
{
    [Fact]
    public void Campo_simple_se_devuelve_igual() => Assert.Equal("abc", CsvEscribir.Campo("abc"));

    [Fact]
    public void Campo_con_coma_se_cita() => Assert.Equal("\"a,b\"", CsvEscribir.Campo("a,b"));

    [Fact]
    public void Campo_con_comillas_se_duplican() => Assert.Equal("\"a\"\"b\"", CsvEscribir.Campo("a\"b"));

    [Fact]
    public void Campo_con_salto_de_linea_se_cita()
    {
        Assert.Equal("\"a\nb\"", CsvEscribir.Campo("a\nb"));
        Assert.Equal("\"a\rb\"", CsvEscribir.Campo("a\rb"));
    }

    [Theory]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("@x", "'@x")]
    [InlineData("-2+3+cmd|' /C calc'!A0", "'-2+3+cmd|' /C calc'!A0")]
    public void Campo_neutraliza_formulas(string entrada, string esperado) => Assert.Equal(esperado, CsvEscribir.Campo(entrada));

    [Theory]
    [InlineData("-3")]
    [InlineData("-3.5")]
    [InlineData("+1")]
    public void Campo_numeros_legitimos_no_se_alteran(string numero) => Assert.Equal(numero, CsvEscribir.Campo(numero));

    [Fact]
    public void Campo_nulo_es_vacio() => Assert.Equal("", CsvEscribir.Campo(null));

    [Fact]
    public void Generar_antepone_bom_y_encabezados()
    {
        var csv = CsvEscribir.Generar(new[] { "Nombre", "Unidad" }, new List<IReadOnlyList<string>>());
        Assert.StartsWith("\uFEFFNombre,Unidad", csv);
    }

    [Fact]
    public void Generar_usa_crlf_y_termina_cada_linea_con_crlf()
    {
        var filas = new List<IReadOnlyList<string>> { new[] { "x", "y" }, new[] { "z", "w" } };
        var csv = CsvEscribir.Generar(new[] { "A", "B" }, filas);
        Assert.Equal("\uFEFFA,B\r\nx,y\r\nz,w\r\n", csv);
    }

    [Fact]
    public void Generar_cita_celdas_con_coma()
    {
        var filas = new List<IReadOnlyList<string>> { new[] { "Perez, Juan", "TI" } };
        var csv = CsvEscribir.Generar(new[] { "Nombre", "Unidad" }, filas);
        Assert.Contains("\"Perez, Juan\",TI\r\n", csv);
    }
}
