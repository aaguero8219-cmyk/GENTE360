using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>GET/PUT /manual-puestos/parametros: permiso gestionar, validacion, RLS y bitacora.</summary>
public class ParametrosManualEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/manual-puestos/parametros";

    private async Task<long> Persona(DatosTenant d, long inst, string cedula, EstadoPersona estado = EstadoPersona.Activo)
    {
        await using var db = d.Admin();
        var p = new Persona { InstitucionId = inst, NumeroIdentificacion = cedula, Nombre = cedula, PrimerApellido = "X", Estado = estado, FechaIngreso = new(2026, 1, 1), FechaBaseAntiguedad = new(2026, 1, 1) };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<(HttpClient c, long inst, long usuario, DatosTenant d)> Gestor(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, $"g@{codigo}.test", permisos: ("manual-puestos", "gestionar"));
        return (d.Cliente(u, inst), inst, u, d);
    }

    [Fact]
    public async Task Get_sin_configurar_da_null_y_put_guarda_y_actualiza_con_bitacora()
    {
        var (c, inst, _, d) = await Gestor("pme-crud");
        var p1 = await Persona(d, inst, "pme-crud-1");
        var p2 = await Persona(d, inst, "pme-crud-2");

        var vacio = await c.GetFromJsonAsync<JsonElement>(Ruta);
        Assert.Equal(JsonValueKind.Null, vacio.GetProperty("personaAprobadoraId").ValueKind);

        var r1 = await c.PutAsJsonAsync(Ruta, new { personaAprobadoraId = p1 });
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var r2 = await c.PutAsJsonAsync(Ruta, new { personaAprobadoraId = p2 });
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var tras = await c.GetFromJsonAsync<JsonElement>(Ruta);
        Assert.Equal(p2, tras.GetProperty("personaAprobadoraId").GetInt64());

        await using var db = d.Admin();
        Assert.Equal(1, await db.ParametrosManualPuestos.CountAsync(x => x.InstitucionId == inst));
        Assert.Equal(2, await db.Bitacora.CountAsync(b => b.InstitucionId == inst && b.Accion == "manual_puestos_parametros_guardados"));
    }

    [Fact]
    public async Task Put_valida_persona_obligatoria_inexistente_o_inactiva()
    {
        var (c, inst, _, d) = await Gestor("pme-val");
        var inactiva = await Persona(d, inst, "pme-val-i", EstadoPersona.Pasivo);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta, new { personaAprobadoraId = (long?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta, new { personaAprobadoraId = 99999999L })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta, new { personaAprobadoraId = inactiva })).StatusCode);
    }

    [Fact]
    public async Task Put_sin_permiso_da_403_pero_get_lee()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("pme-403");
        var u = await d.Usuario(inst, "l@pme-403.test");
        var c = d.Cliente(u, inst);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(Ruta, new { personaAprobadoraId = 1 })).StatusCode);
    }

    [Fact]
    public async Task Rls_aisla_los_parametros_entre_instituciones()
    {
        var (ca, ia, _, da) = await Gestor("pme-rls-a");
        var (cb, ib, _, db_) = await Gestor("pme-rls-b");
        var pa = await Persona(da, ia, "pme-rls-pa");
        Assert.Equal(HttpStatusCode.OK, (await ca.PutAsJsonAsync(Ruta, new { personaAprobadoraId = pa })).StatusCode);
        var b = await cb.GetFromJsonAsync<JsonElement>(Ruta);
        Assert.Equal(JsonValueKind.Null, b.GetProperty("personaAprobadoraId").ValueKind);
        // B no puede nombrar a una persona de A.
        Assert.Equal(HttpStatusCode.BadRequest, (await cb.PutAsJsonAsync(Ruta, new { personaAprobadoraId = pa })).StatusCode);
    }

    [Fact]
    public async Task Rls_a_nivel_de_tabla_con_el_rol_de_la_app()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("pme-tab-a");
        var b = await d.Institucion("pme-tab-b");
        var pa = await Persona(d, a, "pme-tab-pa");
        var pb = await Persona(d, b, "pme-tab-pb");
        await using (var db = d.Admin())
        {
            db.ParametrosManualPuestos.AddRange(
                new Gente360.Dominio.ManualPuestos.ParametrosManualPuestos { InstitucionId = a, PersonaAprobadoraId = pa },
                new Gente360.Dominio.ManualPuestos.ParametrosManualPuestos { InstitucionId = b, PersonaAprobadoraId = pb });
            await db.SaveChangesAsync();
        }
        foreach (var inst in new[] { a, b })
        {
            await using var cn = new Npgsql.NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new Npgsql.NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
            await using var cmd = new Npgsql.NpgsqlCommand("SELECT count(*)::int FROM parametros_manual_puestos", cn);
            Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
        }
    }

    [Fact]
    public async Task Una_sola_fila_por_institucion_a_nivel_de_base()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("pme-uq");
        var p = await Persona(d, inst, "pme-uq-p");
        await using var db = d.Admin();
        db.ParametrosManualPuestos.Add(new Gente360.Dominio.ManualPuestos.ParametrosManualPuestos { InstitucionId = inst, PersonaAprobadoraId = p });
        await db.SaveChangesAsync();
        await using var db2 = d.Admin();
        db2.ParametrosManualPuestos.Add(new Gente360.Dominio.ManualPuestos.ParametrosManualPuestos { InstitucionId = inst, PersonaAprobadoraId = p });
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }
}
