using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Infraestructura.Asistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion.Asistencia;

public class MarcaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record MarcaDto(long Id, long PersonaId, DateOnly Fecha, DateTimeOffset Momento, string Tipo, string Origen);

    private static async Task<long> InsertarMarca(DatosTenant d, long inst, long persona)
    {
        await using var db = d.Admin();
        var m = new Marca
        {
            InstitucionId = inst, PersonaId = persona, Fecha = new DateOnly(2027, 3, 1), Momento = DateTimeOffset.UtcNow,
            Tipo = TipoMarca.Entrada, Origen = OrigenMarca.Web, CreadoPor = "1",
        };
        db.Marcas.Add(m);
        await db.SaveChangesAsync();
        return m.Id;
    }

    [Fact]
    public async Task Marcar_registra_entrada_del_actor()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("marca-ok");
        var persona = await VacSiembra.Persona(d, inst, "marca-ok", null, conPrograma: false);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@marca-ok.test", persona, ("asistencia", "marcar")), inst);

        var antes = DateTimeOffset.UtcNow;
        var r = await c.PostAsJsonAsync("/me/asistencia/marcas", new { Tipo = "Entrada", Origen = "Movil" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var m = (await r.Content.ReadFromJsonAsync<MarcaDto>())!;
        Assert.Equal(persona, m.PersonaId);
        Assert.Equal("Entrada", m.Tipo);
        Assert.Equal("Movil", m.Origen);
        Assert.True(m.Momento >= antes.AddSeconds(-1));

        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var guardada = await new MarcaRepositorio(db).DelDiaAsync(inst, persona, m.Fecha);
        var g = Assert.Single(guardada);
        Assert.Equal(m.Id, g.Id);
        Assert.Equal(OrigenMarca.Movil, g.Origen);
        Assert.False(string.IsNullOrEmpty(g.CreadoPor));
    }

    [Fact]
    public async Task Marcar_sin_permiso_recibe_403()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("marca-403");
        var persona = await VacSiembra.Persona(d, inst, "marca-403", null, conPrograma: false);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@marca-403.test", persona), inst);
        var r = await c.PostAsJsonAsync("/me/asistencia/marcas", new { Tipo = "Entrada", Origen = "Web" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Marca_respeta_RLS_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("marca-rls-a");
        var b = await d.Institucion("marca-rls-b");
        var persona = await VacSiembra.Persona(d, a, "marca-rls-a", null, conPrograma: false);
        await InsertarMarca(d, a, persona);

        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            Assert.Single(await db.Marcas.ToListAsync());
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
            Assert.Empty(await db.Marcas.ToListAsync());
    }

    [Fact]
    public async Task No_existe_camino_para_borrar_ni_editar_una_marca()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("marca-append");
        var persona = await VacSiembra.Persona(d, inst, "marca-append", null, conPrograma: false);
        var id = await InsertarMarca(d, inst, persona);

        // El propio rol de la app (gente360_app) no tiene UPDATE ni DELETE sobre la tabla.
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        foreach (var sql in new[] { $"UPDATE marca SET tipo = 'Salida' WHERE id = {id}", $"DELETE FROM marca WHERE id = {id}" })
        {
            await using var cmd = new NpgsqlCommand(sql, cn);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
        }

        await using var db = d.Admin();
        Assert.Equal(TipoMarca.Entrada, (await db.Marcas.AsNoTracking().SingleAsync(m => m.Id == id)).Tipo);
    }
}
