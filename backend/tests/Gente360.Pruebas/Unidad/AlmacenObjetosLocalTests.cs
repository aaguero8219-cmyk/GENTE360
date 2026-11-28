using Gente360.Infraestructura.Documentos;
using Microsoft.Extensions.Configuration;

namespace Gente360.Pruebas.Unidad;

public sealed class AlmacenObjetosLocalTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "gente360-almacen-ut-" + Guid.NewGuid().ToString("N"));
    private readonly AlmacenObjetosLocal _almacen;

    public AlmacenObjetosLocalTests() =>
        _almacen = new AlmacenObjetosLocal(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Almacen:Ruta"] = _raiz }).Build());

    public void Dispose() { try { Directory.Delete(_raiz, true); } catch (IOException) { } }

    [Fact]
    public async Task Guardar_y_abrir_devuelve_los_mismos_bytes()
    {
        var bytes = Enumerable.Range(0, 5000).Select(i => (byte)(i % 256)).ToArray();
        var referencia = await _almacen.GuardarAsync(new MemoryStream(bytes), "../../peligroso.pdf");

        Assert.DoesNotContain("..", referencia); // el nombre del cliente no entra en la referencia
        await using var s = await _almacen.AbrirAsync(referencia);
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms);
        Assert.Equal(bytes, ms.ToArray());
        Assert.StartsWith(Path.GetFullPath(_raiz), Path.GetFullPath(Path.Combine(_raiz, referencia)));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("../../etc/passwd")]
    [InlineData("2026/11/../../../secreto")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("2026/11")]                                   // faltan segmentos
    [InlineData("2026/11/abc")]                               // guid corto
    [InlineData("202/11/0123456789abcdef0123456789abcdef")]   // anio corto
    [InlineData("2026/1/0123456789abcdef0123456789abcdef")]   // mes corto
    [InlineData("2026/11/0123456789abcdef0123456789abcdef/x")] // segmento extra
    [InlineData("2026/11/0123456789abcdef0123456789abcde.")]  // caracter no alfanumerico
    [InlineData("")]
    public async Task Abrir_rechaza_referencias_invalidas(string referencia)
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => _almacen.AbrirAsync(referencia));
    }

    [Fact]
    public async Task Abrir_objeto_inexistente_falla_con_claridad()
    {
        var ex = await Assert.ThrowsAsync<FileNotFoundException>(() => _almacen.AbrirAsync("2026/11/0123456789abcdef0123456789abcdef"));
        Assert.Contains("inexistente", ex.Message);
    }

    [Fact]
    public async Task Guardar_fallido_no_deja_archivo_parcial()
    {
        await Assert.ThrowsAsync<IOException>(() => _almacen.GuardarAsync(new FlujoQueFalla(), "x.pdf"));
        Assert.Empty(Directory.Exists(_raiz) ? Directory.GetFiles(_raiz, "*", SearchOption.AllDirectories) : []);
    }

    private sealed class FlujoQueFalla : Stream
    {
        private int _leidos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Yield();
            if (_leidos++ > 0) throw new IOException("falla a mitad");
            buffer.Span[..10].Fill(1);
            return 10;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
