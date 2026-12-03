using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Esquema de constancias (Inc 13): las dos tablas existen; constancia_emitida tiene RLS
/// habilitada (tabla del tenant) y verificacion_constancia NO (excepcion deliberada: el
/// endpoint publico la lee por codigo entre instituciones, diseno 5.1.3); y el permiso
/// 'constancias.emitir' quedo en el catalogo. Se verifica contra la base real (Testcontainers).
/// </summary>
public class ConstanciasEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("constancia_emitida")]
    [InlineData("verificacion_constancia")]
    public async Task La_tabla_existe(string tabla)
    {
        await using var db = new DatosTenant(pg).Admin();
        var existe = await db.Database
            .SqlQuery<bool>($@"SELECT EXISTS (SELECT 1 FROM pg_class WHERE relname = {tabla} AND relkind = 'r') AS ""Value""")
            .SingleAsync();
        Assert.True(existe);
    }

    [Fact]
    public async Task Constancia_emitida_tiene_rls_habilitada()
    {
        await using var db = new DatosTenant(pg).Admin();
        var rls = await db.Database
            .SqlQuery<bool>($@"SELECT relrowsecurity AS ""Value"" FROM pg_class WHERE relname = 'constancia_emitida'")
            .SingleAsync();
        Assert.True(rls);
    }

    [Fact]
    public async Task Verificacion_constancia_no_tiene_rls_habilitada()
    {
        await using var db = new DatosTenant(pg).Admin();
        var rls = await db.Database
            .SqlQuery<bool>($@"SELECT relrowsecurity AS ""Value"" FROM pg_class WHERE relname = 'verificacion_constancia'")
            .SingleAsync();
        Assert.False(rls);
    }

    [Fact]
    public async Task El_permiso_constancias_emitir_esta_en_el_catalogo()
    {
        await using var db = new DatosTenant(pg).Admin();
        var existe = await db.Database
            .SqlQuery<bool>($@"SELECT EXISTS (SELECT 1 FROM permiso WHERE recurso = 'constancias' AND accion = 'emitir') AS ""Value""")
            .SingleAsync();
        Assert.True(existe);
    }
}
