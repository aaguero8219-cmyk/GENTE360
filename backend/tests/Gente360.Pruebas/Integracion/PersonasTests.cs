using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

public class PersonasTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record PersonaDto(long Id, string TipoIdentificacion, string NumeroIdentificacion, string Nombre,
        string PrimerApellido, string Estado);
    private record PaginaDto(List<PersonaDto> Items, int Total, int Pagina, int Tamano);

    private static object Alta(string numero, string nombre = "Ana", string apellido = "Mora", long? unidadId = null,
        string tipo = "Cedula") => new
    {
        tipoIdentificacion = tipo, numeroIdentificacion = numero, nombre, primerApellido = apellido,
        segundoApellido = "Rojas", unidadId,
    };

    private async Task<(DatosTenant Datos, long Inst, HttpClient Cliente)> Entorno(string codigo)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var u = await datos.Usuario(inst, $"rh@{codigo}.test", permisos: [("personas", "ver"), ("personas", "editar")]);
        return (datos, inst, datos.Cliente(u, inst));
    }

    [Fact]
    public async Task Crea_persona_y_aparece_en_directorio()
    {
        var (_, _, c) = await Entorno("per-crea");

        var r = await c.PostAsJsonAsync("/personas", Alta("1-0001-0001"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creada = (await r.Content.ReadFromJsonAsync<PersonaDto>())!;
        Assert.Equal("Activo", creada.Estado);

        var pagina = await c.GetFromJsonAsync<PaginaDto>("/personas");
        Assert.Contains(pagina!.Items, p => p.Id == creada.Id);
        var detalle = await c.GetFromJsonAsync<PersonaDto>($"/personas/{creada.Id}");
        Assert.Equal("1-0001-0001", detalle!.NumeroIdentificacion);
    }

    [Fact]
    public async Task Busca_por_identificacion_y_nombre_y_pagina()
    {
        var (_, _, c) = await Entorno("per-busca");
        await c.PostAsJsonAsync("/personas", Alta("2-0002-0002", "Luis", "Vargas"));
        await c.PostAsJsonAsync("/personas", Alta("2-0002-0003", "Marta", "Vargas"));
        await c.PostAsJsonAsync("/personas", Alta("2-0002-0004", "Pedro", "Soto"));

        var porId = await c.GetFromJsonAsync<PaginaDto>("/personas?q=2-0002-0003");
        Assert.Single(porId!.Items);
        Assert.Equal("Marta", porId.Items[0].Nombre);

        var porNombre = await c.GetFromJsonAsync<PaginaDto>("/personas?q=vargas");
        Assert.Equal(2, porNombre!.Total);

        // Un % literal no actua como comodin ni rompe la consulta.
        var comodin = await c.GetFromJsonAsync<PaginaDto>("/personas?q=%25");
        Assert.Equal(0, comodin!.Total);

        var p1 = await c.GetFromJsonAsync<PaginaDto>("/personas?tamano=2&pagina=1");
        var p2 = await c.GetFromJsonAsync<PaginaDto>("/personas?tamano=2&pagina=2");
        Assert.Equal(3, p1!.Total);
        Assert.Equal(2, p1.Items.Count);
        Assert.Single(p2!.Items);
    }

    [Fact]
    public async Task Filtra_por_estado_y_unidad()
    {
        var (datos, inst, c) = await Entorno("per-filtra");
        await using (var db = datos.Admin())
        {
            db.Unidades.Add(new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = "UF", Nombre = "UF" });
            await db.SaveChangesAsync();
        }
        long unidad;
        await using (var db = datos.Admin()) unidad = (await db.Unidades.SingleAsync(u => u.InstitucionId == inst && u.Codigo == "UF")).Id;

        var a = (await (await c.PostAsJsonAsync("/personas", Alta("3-0003-0001", unidadId: unidad))).Content.ReadFromJsonAsync<PersonaDto>())!;
        var b = (await (await c.PostAsJsonAsync("/personas", Alta("3-0003-0002"))).Content.ReadFromJsonAsync<PersonaDto>())!;
        await using (var db = datos.Admin())
            await db.Personas.Where(p => p.Id == b.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Estado, EstadoPersona.Pasivo));

        var pasivos = await c.GetFromJsonAsync<PaginaDto>("/personas?estado=Pasivo");
        Assert.Equal([b.Id], pasivos!.Items.Select(p => p.Id));
        var activos = await c.GetFromJsonAsync<PaginaDto>("/personas?estado=Activo");
        Assert.Equal([a.Id], activos!.Items.Select(p => p.Id));
        var porUnidad = await c.GetFromJsonAsync<PaginaDto>($"/personas?unidadId={unidad}");
        Assert.Equal([a.Id], porUnidad!.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task Reingreso_reabre_mismo_expediente_sin_duplicar()
    {
        var (datos, inst, c) = await Entorno("per-reing");
        var primera = (await (await c.PostAsJsonAsync("/personas", Alta("4-0004-0001"))).Content.ReadFromJsonAsync<PersonaDto>())!;
        await using (var db = datos.Admin())
            await db.Personas.Where(p => p.Id == primera.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Estado, EstadoPersona.Pasivo));

        var r = await c.PostAsJsonAsync("/personas", Alta("4-0004-0001", "Ana Maria"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var reabierta = (await r.Content.ReadFromJsonAsync<PersonaDto>())!;
        Assert.Equal(primera.Id, reabierta.Id);
        Assert.Equal("Activo", reabierta.Estado);
        Assert.Equal("Ana Maria", reabierta.Nombre);
        await using var adm = datos.Admin();
        Assert.Equal(1, await adm.Personas.CountAsync(p => p.InstitucionId == inst && p.NumeroIdentificacion == "4-0004-0001"));
    }

    [Fact]
    public async Task Identificacion_duplicada_activa_se_rechaza()
    {
        var (_, _, c) = await Entorno("per-dup");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/personas", Alta("5-0005-0001"))).StatusCode);

        var r = await c.PostAsJsonAsync("/personas", Alta("5-0005-0001"));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Misma_identificacion_en_otra_institucion_es_otra_persona()
    {
        var (_, _, c1) = await Entorno("per-t1");
        var (_, _, c2) = await Entorno("per-t2");
        var a = await c1.PostAsJsonAsync("/personas", Alta("6-0006-0001"));
        var b = await c2.PostAsJsonAsync("/personas", Alta("6-0006-0001"));
        Assert.Equal(HttpStatusCode.Created, a.StatusCode);
        Assert.Equal(HttpStatusCode.Created, b.StatusCode);
        var idA = (await a.Content.ReadFromJsonAsync<PersonaDto>())!.Id;

        // el directorio y el detalle de otra institucion no ven la persona
        Assert.DoesNotContain((await c2.GetFromJsonAsync<PaginaDto>("/personas"))!.Items, p => p.Id == idA);
        Assert.Equal(HttpStatusCode.NotFound, (await c2.GetAsync($"/personas/{idA}")).StatusCode);
    }

    [Fact]
    public async Task Requiere_permisos_y_valida_datos()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("per-perm");
        var solo = await datos.Usuario(inst, "ver@perm.test", permisos: ("personas", "ver"));
        var nada = await datos.Usuario(inst, "nada@perm.test");
        var editor = await datos.Usuario(inst, "ed@perm.test", permisos: [("personas", "ver"), ("personas", "editar")]);

        var cVer = datos.Cliente(solo, inst);
        Assert.Equal(HttpStatusCode.OK, (await cVer.GetAsync("/personas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cVer.PostAsJsonAsync("/personas", Alta("7-0007-0001"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await datos.Cliente(nada, inst).GetAsync("/personas")).StatusCode);

        var cEd = datos.Cliente(editor, inst);
        Assert.Equal(HttpStatusCode.BadRequest, (await cEd.PostAsJsonAsync("/personas", Alta("", "Ana"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cEd.PostAsJsonAsync("/personas", Alta("7-0007-0002", tipo: "Otro"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cEd.PostAsJsonAsync("/personas", Alta("7-0007-0003", unidadId: 999999))).StatusCode);
    }

    [Fact]
    public async Task Guarda_y_muestra_campos_jsonb()
    {
        var (_, _, c) = await Entorno("per-json");
        var r = await c.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Dimex", numeroIdentificacion = "155800000001", nombre = "Li", primerApellido = "Chen",
            contactosEmergencia = new[] { new { nombre = "Wei", telefono = "8888-0000" } },
            beneficiarios = new[] { new { nombre = "Mei", porcentaje = 100 } },
            camposAdicionales = new { talla = "M" },
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<PersonaDto>())!.Id;

        var texto = await c.GetStringAsync($"/personas/{id}");
        Assert.Contains("8888-0000", texto);
        Assert.Contains("\"porcentaje\":100", texto);
        Assert.Contains("\"talla\":\"M\"", texto);
    }

    [Fact]
    public async Task Jefatura_de_unidad_debe_ser_persona_de_la_misma_institucion()
    {
        var (datos, inst, c) = await Entorno("per-jef1");
        var (_, _, c2) = await Entorno("per-jef2");
        var propia = (await (await c.PostAsJsonAsync("/personas", Alta("8-0008-0001"))).Content.ReadFromJsonAsync<PersonaDto>())!;
        var ajena = (await (await c2.PostAsJsonAsync("/personas", Alta("8-0008-0002"))).Content.ReadFromJsonAsync<PersonaDto>())!;
        await using var db = datos.Admin();
        var u = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = "J", Nombre = "J", JefaturaPersonaId = propia.Id };
        db.Unidades.Add(u);
        await db.SaveChangesAsync(); // jefatura propia: valida

        u.JefaturaPersonaId = ajena.Id;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private record Fechas(long Id, DateOnly FechaIngreso, DateOnly FechaBaseAntiguedad, string NumeroIdentificacion);

    [Fact]
    public async Task Duplicado_en_preingreso_se_rechaza()
    {
        var (datos, _, c) = await Entorno("per-pre");
        var p = (await (await c.PostAsJsonAsync("/personas", Alta("9-0009-0001"))).Content.ReadFromJsonAsync<PersonaDto>())!;
        await using (var db = datos.Admin())
            await db.Personas.Where(x => x.Id == p.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoPersona.Preingreso));

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/personas", Alta("9-0009-0001"))).StatusCode);
    }

    [Fact]
    public async Task Busqueda_escapa_el_guion_bajo_y_limita_q_y_pagina()
    {
        var (_, _, c) = await Entorno("per-esc");
        await c.PostAsJsonAsync("/personas", Alta("1-1111-1111", "Zxa", "Qwe"));

        Assert.Equal(1, (await c.GetFromJsonAsync<PaginaDto>("/personas?q=zxa"))!.Total);
        Assert.Equal(0, (await c.GetFromJsonAsync<PaginaDto>("/personas?q=z_a"))!.Total); // '_' literal, no comodin
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/personas?q=" + new string('a', 101))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/personas?q=a+b+c+d+e+f")).StatusCode);
        var enorme = await c.GetAsync($"/personas?pagina={int.MaxValue}&tamano=100");
        Assert.Equal(HttpStatusCode.OK, enorme.StatusCode);
        var negativa = await c.GetFromJsonAsync<PaginaDto>("/personas?pagina=-5");
        Assert.Equal(1, negativa!.Pagina);
    }

    [Fact]
    public async Task Identificacion_se_normaliza_y_no_duplica_por_mayusculas()
    {
        var (_, _, c) = await Entorno("per-norm");
        var r1 = await c.PostAsJsonAsync("/personas", Alta("  ab-123 ", tipo: "Pasaporte"));
        Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        Assert.Equal("AB-123", (await r1.Content.ReadFromJsonAsync<PersonaDto>())!.NumeroIdentificacion);

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/personas", Alta("AB-123", tipo: "Pasaporte"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/personas", Alta("Ab-123", tipo: "Pasaporte"))).StatusCode);
    }

    [Fact]
    public async Task Reingreso_conserva_la_antiguedad_si_no_se_envia_y_la_usa_si_se_envia()
    {
        var (datos, _, c) = await Entorno("per-ant");
        var alta = await c.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "1-2222-2222", nombre = "Ana", primerApellido = "Mora",
            fechaIngreso = "2015-03-01",
        });
        var id = (await alta.Content.ReadFromJsonAsync<Fechas>())!.Id;
        Assert.Equal(new DateOnly(2015, 3, 1), (await c.GetFromJsonAsync<Fechas>($"/personas/{id}"))!.FechaBaseAntiguedad);
        await using (var db = datos.Admin())
            await db.Personas.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoPersona.Pasivo));

        var r = await c.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "1-2222-2222", nombre = "Ana", primerApellido = "Mora",
            fechaIngreso = "2024-06-10",
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var f = (await r.Content.ReadFromJsonAsync<Fechas>())!;
        Assert.Equal(new DateOnly(2024, 6, 10), f.FechaIngreso);
        Assert.Equal(new DateOnly(2015, 3, 1), f.FechaBaseAntiguedad); // antiguedad preservada

        await using (var db = datos.Admin())
            await db.Personas.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoPersona.Pasivo));
        var r2 = await c.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "1-2222-2222", nombre = "Ana", primerApellido = "Mora",
            fechaIngreso = "2025-01-02", fechaBaseAntiguedad = "2020-01-01",
        });
        Assert.Equal(new DateOnly(2020, 1, 1), (await r2.Content.ReadFromJsonAsync<Fechas>())!.FechaBaseAntiguedad);
    }

    [Fact]
    public async Task Reingresos_concurrentes_solo_uno_gana()
    {
        var (datos, inst, c) = await Entorno("per-conc");
        var id = (await (await c.PostAsJsonAsync("/personas", Alta("1-3333-3333"))).Content.ReadFromJsonAsync<PersonaDto>())!.Id;
        await using (var db = datos.Admin())
            await db.Personas.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoPersona.Pasivo));
        var u = await datos.Usuario(inst, "otro@per-conc.test", permisos: [("personas", "ver"), ("personas", "editar")]);
        var c2 = datos.Cliente(u, inst);

        var tareas = new[]
        {
            Task.Run(() => c.PostAsJsonAsync("/personas", Alta("1-3333-3333", "Uno"))),
            Task.Run(() => c2.PostAsJsonAsync("/personas", Alta("1-3333-3333", "Dos"))),
        };
        var estados = (await Task.WhenAll(tareas)).Select(r => r.StatusCode).Order().ToList();

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], estados);
        await using var adm = datos.Admin();
        Assert.Equal(1, await adm.Bitacora.CountAsync(b => b.InstitucionId == inst && b.Accion == "persona_reingreso" && b.EntidadId == id.ToString()));
        Assert.Equal(1, await adm.Personas.CountAsync(p => p.InstitucionId == inst && p.NumeroIdentificacion == "1-3333-3333"));
    }

    [Fact]
    public async Task Fecha_de_ingreso_por_defecto_usa_el_reloj_de_Costa_Rica()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("per-reloj");
        var u = await datos.Usuario(inst, "rh@per-reloj.test", permisos: [("personas", "ver"), ("personas", "editar")]);
        var fabrica = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<Gente360.Dominio.Comun.IReloj>(new RelojFijo(new DateOnly(2031, 7, 4)))));
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", u.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());

        var r = await c.PostAsJsonAsync("/personas", Alta("1-4444-4444"));

        var f = (await r.Content.ReadFromJsonAsync<Fechas>())!;
        Assert.Equal(new DateOnly(2031, 7, 4), f.FechaIngreso);
        Assert.Equal(new DateOnly(2031, 7, 4), f.FechaBaseAntiguedad);
    }

    private sealed class RelojFijo(DateOnly hoy) : Gente360.Dominio.Comun.IReloj
    {
        public DateOnly HoyCR() => hoy;
    }

    private sealed class TiempoFijo(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    [Fact]
    public void RelojCR_usa_UTC_menos_6()
    {
        // 03:00 UTC del 1 de enero = 21:00 del 31 de diciembre en Costa Rica.
        var reloj = new Gente360.Infraestructura.Comun.RelojCR(new TiempoFijo(new DateTimeOffset(2026, 1, 1, 3, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2025, 12, 31), reloj.HoyCR());
        var manana = new Gente360.Infraestructura.Comun.RelojCR(new TiempoFijo(new DateTimeOffset(2026, 1, 1, 6, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 1, 1), manana.HoyCR());
    }

    [Fact]
    public async Task Persona_aislada_por_RLS_en_la_base()
    {
        var datos = new DatosTenant(pg);
        long a = await datos.Institucion("per-rls-a"), b = await datos.Institucion("per-rls-b");
        long idA;
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            var p = new Persona
            {
                InstitucionId = a, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "RLS-1",
                Nombre = "R", PrimerApellido = "L", FechaIngreso = new DateOnly(2020, 1, 1),
                FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            dbA.Personas.Add(p);
            await dbA.SaveChangesAsync();
            idA = p.Id;
        }
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a })) // control positivo
            Assert.Contains(await dbA.Personas.ToListAsync(), x => x.Id == idA);
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
            Assert.DoesNotContain(await dbB.Personas.ToListAsync(), x => x.Id == idA);
        await using (var dbP = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = null }))
            Assert.Empty(await dbP.Personas.ToListAsync());
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b })) // B no puede insertar en A
        {
            dbB.Personas.Add(new Persona
            {
                InstitucionId = a, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "RLS-2",
                Nombre = "R", PrimerApellido = "L", FechaCreacion = DateTimeOffset.UtcNow,
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => dbB.SaveChangesAsync());
        }
    }
}
