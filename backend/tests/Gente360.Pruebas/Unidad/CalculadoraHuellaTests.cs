using System.Text;
using Gente360.Dominio.Documentos;

namespace Gente360.Pruebas.Unidad;

public class CalculadoraHuellaTests
{
    [Fact]
    public void Sha256_de_contenido_conocido()
    {
        // Vector del estandar FIPS 180-2: SHA-256("abc")
        using var s = new MemoryStream(Encoding.ASCII.GetBytes("abc"));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", CalculadoraHuella.Sha256(s));
    }

    [Fact]
    public void Sha256_de_contenido_vacio()
    {
        using var s = new MemoryStream();
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", CalculadoraHuella.Sha256(s));
    }

    [Fact]
    public async Task Sha256Async_coincide_con_la_version_sincrona()
    {
        var bytes = Enumerable.Range(0, 100_000).Select(i => (byte)(i % 251)).ToArray();
        using var a = new MemoryStream(bytes);
        using var b = new MemoryStream(bytes);
        Assert.Equal(CalculadoraHuella.Sha256(a), await CalculadoraHuella.Sha256Async(b));
    }
}
