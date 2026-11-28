using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente.Antiguedad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class AntiguedadTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record AntiguedadDto(long PersonaId, DateOnly FechaBase, DateOnly FechaCorte, int Anios, int Meses,
        int Semanas, int Dias, int DiasTotales, int DiasNoComputables);

    private static async Task<(DatosTenant Datos, long Inst, HttpClient Cliente, long Persona)> Entorno(PostgresFixture pg, string codigo)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var u = await datos.Usuario(inst, $"rh@{codigo}.test", permisos: [("personas", "ver"), ("personas", "editar")]);
        var c = datos.Cliente(u, inst);
        var r = await c.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "1-" + codigo, nombre = "Ana", primerApellido = "Mora",
            fechaIngreso = "2020-01-15",
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetInt64();
        return (datos, inst, c, id);
    }

    private static async Task Licencia(DatosTenant datos, long inst, long persona, string desde, string? hasta)
    {
        await using var db = datos.Admin();
        db.PeriodosNoComputables.Add(new PeriodoNoComputable
        {
            InstitucionId = inst, PersonaId = persona, Desde = DateOnly.Parse(desde),
            Hasta = hasta is null ? null : DateOnly.Parse(hasta), FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Endpoint_calcula_con_y_sin_licencia_sin_goce()
    {
        var (datos, inst, c, p) = await Entorno(pg, "ant-lic");
        var sin = await c.GetFromJsonAsync<AntiguedadDto>($"/personas/{p}/antiguedad?fecha=2023-03-30");
        Assert.Equal((3, 2, 2, 1, 0), (sin!.Anios, sin.Meses, sin.Semanas, sin.Dias, sin.DiasNoComputables));

        await Licencia(datos, inst, p, "2021-01-01", "2021-01-30");
        var con = await c.GetFromJsonAsync<AntiguedadDto>($"/personas/{p}/antiguedad?fecha=2023-03-30");
        Assert.Equal(30, con!.DiasNoComputables);
        Assert.Equal(sin.DiasTotales - 30, con.DiasTotales);
        Assert.Equal((3, 1, 2, 2), (con.Anios, con.Meses, con.Semanas, con.Dias));

        // a una fecha de corte anterior a la licencia no se descuenta nada
        var antes = await c.GetFromJsonAsync<AntiguedadDto>($"/personas/{p}/antiguedad?fecha=2020-12-31");
        Assert.Equal(0, antes!.DiasNoComputables);
    }

    [Fact]
    public async Task Sin_fecha_usa_hoy_y_persona_inexistente_da_404()
    {
        var (_, _, c, p) = await Entorno(pg, "ant-hoy");
        var r = await c.GetFromJsonAsync<AntiguedadDto>($"/personas/{p}/antiguedad");
        Assert.True(r!.FechaCorte >= new DateOnly(2026, 1, 1));
        Assert.Equal(new DateOnly(2020, 1, 15), r.FechaBase);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/personas/999999/antiguedad")).StatusCode);
    }

    [Fact]
    public async Task Requiere_permiso_personas_ver()
    {
        var (datos, inst, _, p) = await Entorno(pg, "ant-perm");
        var sinPermiso = datos.Cliente(await datos.Usuario(inst, "x@ant-perm.test"), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"/personas/{p}/antiguedad")).StatusCode);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_la_persona_ni_sus_periodos()
    {
        var (datos, inst, _, p) = await Entorno(pg, "ant-a");
        await Licencia(datos, inst, p, "2021-01-01", "2021-01-30");
        var otra = await datos.Institucion("ant-b");
        var u = await datos.Usuario(otra, "rh@ant-b.test", permisos: [("personas", "ver")]);
        Assert.Equal(HttpStatusCode.NotFound, (await datos.Cliente(u, otra).GetAsync($"/personas/{p}/antiguedad")).StatusCode);

        // RLS: el rol de la app, con el contexto de la otra institucion, no ve la fila
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = otra });
        Assert.Empty(await db.PeriodosNoComputables.ToListAsync());
    }

    [Fact]
    public async Task Check_de_base_rechaza_periodo_invertido_o_tipo_desconocido()
    {
        var (datos, inst, _, p) = await Entorno(pg, "ant-chk");
        await using var db = datos.Admin();
        var ex1 = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO periodo_no_computable (institucion_id, persona_id, tipo, desde, hasta, fecha_creacion) VALUES ({inst}, {p}, 'licencia_sin_goce', '2021-02-01', '2021-01-01', now())"));
        Assert.Contains("23514", ex1.ToString());
        var ex2 = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO periodo_no_computable (institucion_id, persona_id, tipo, desde, hasta, fecha_creacion) VALUES ({inst}, {p}, 'otro', '2021-01-01', '2021-01-02', now())"));
        Assert.Contains("23514", ex2.ToString());
    }
}
