using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Catalogos;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>GET/PUT /manual-puestos/clases/{id}/descripcion y POST .../nueva-version (RQ 08-03/08-04).</summary>
public class DescripcionPuestoEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Ruta(long clase) => $"/manual-puestos/clases/{clase}/descripcion";

    private async Task<(HttpClient c, long inst, long usuario, DatosTenant d)> Gestor(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, $"g@{codigo}.test", permisos: ("manual-puestos", "gestionar"));
        return (d.Cliente(u, inst), inst, u, d);
    }

    private static async Task<long> Clase(DatosTenant d, long inst, string cod)
    {
        await using var db = d.Admin();
        var x = new ClasePuesto { InstitucionId = inst, Codigo = cod, Nombre = cod };
        db.ClasesPuesto.Add(x);
        await db.SaveChangesAsync();
        return x.Id;
    }

    private static async Task<long> Grado(DatosTenant d, long inst, string nombre, TipoCategoriaGrado tipo)
    {
        await using var db = d.Admin();
        var x = new CatalogoGradoAcademico { InstitucionId = inst, Nombre = nombre, TipoCategoria = tipo };
        db.CatalogoGradosAcademicos.Add(x);
        await db.SaveChangesAsync();
        return x.Id;
    }

    private static object Cuerpo(long? grado, object? extra = null, string? proposito = "Prop", object[]? items = null) => new
    {
        proposito,
        resultadosEsperados = "Res",
        impactoGestion = "Imp",
        relacionesTrabajo = "Rel",
        activosEquipoMateriales = "Act",
        independenciaFuncional = "Ind",
        medioAmbiente = "Amb",
        personalACargo = "Ninguno",
        polizaFidelidad = true,
        catalogoGradoAcademicoId = grado,
        categoria = extra,
        items = items ?? new object[]
        {
            new { tipo = "Experiencia", texto = "2 a\u00f1os" },
            new { tipo = "Capacitacion", texto = "Excel" },
        },
    };

    [Fact]
    public async Task Put_crea_borrador_deriva_categoria_e_ignora_la_del_cliente()
    {
        var (c, inst, _, d) = await Gestor("dp-put");
        var clase = await Clase(d, inst, "dp-put-c");
        var grado = await Grado(d, inst, "Licenciatura", TipoCategoriaGrado.Profesional);

        var r = await c.PutAsJsonAsync(Ruta(clase), Cuerpo(grado, extra: "NoProfesional"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Borrador", j.GetProperty("estado").GetString());
        Assert.Equal(1, j.GetProperty("version").GetInt32());
        Assert.Equal("Profesional", j.GetProperty("categoria").GetString());
        Assert.Equal("dp-put-c", j.GetProperty("codigoClase").GetString());
        Assert.Equal(2, j.GetProperty("items").GetArrayLength());

        // Segundo PUT edita el mismo borrador y reemplaza los items.
        var grado2 = await Grado(d, inst, "Bachiller", TipoCategoriaGrado.NoProfesional);
        var r2 = await c.PutAsJsonAsync(Ruta(clase), Cuerpo(grado2, proposito: "Nuevo",
            items: [new { tipo = "Legal", texto = "Colegiatura" }]));
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var j2 = await r2.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(j.GetProperty("id").GetInt64(), j2.GetProperty("id").GetInt64());
        Assert.Equal("NoProfesional", j2.GetProperty("categoria").GetString());
        Assert.Equal(1, j2.GetProperty("items").GetArrayLength());

        await using var db = d.Admin();
        Assert.Equal(1, await db.DescripcionesPuesto.CountAsync(x => x.ClasePuestoId == clase));
        Assert.Equal(1, await db.ItemsDescripcionPuesto.CountAsync(x => x.DescripcionPuestoId == j.GetProperty("id").GetInt64()));
        Assert.Equal(2, await db.Bitacora.CountAsync(b => b.InstitucionId == inst && b.Accion == "manual_puesto_descripcion_guardada"));
    }

    [Fact]
    public async Task Put_rechaza_obligatorios_vacios_grado_inexistente_y_items_sin_texto_o_tipo_invalido()
    {
        var (c, inst, _, d) = await Gestor("dp-val");
        var clase = await Clase(d, inst, "dp-val-c");
        var grado = await Grado(d, inst, "Lic", TipoCategoriaGrado.Profesional);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta(clase), Cuerpo(grado, proposito: " "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta(clase), Cuerpo(null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta(clase), Cuerpo(99999999L))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta(clase), Cuerpo(grado, items: [new { tipo = "Experiencia", texto = "" }]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta(clase), Cuerpo(grado, items: [new { tipo = "Zzz", texto = "x" }]))).StatusCode);
        await using var db = d.Admin();
        Assert.Equal(0, await db.DescripcionesPuesto.CountAsync(x => x.ClasePuestoId == clase));
    }

    [Fact]
    public async Task Put_sin_permiso_403_clase_inexistente_404()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dp-403");
        var u = await d.Usuario(inst, "l@dp-403.test");
        var c = d.Cliente(u, inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(Ruta(1), Cuerpo(1))).StatusCode);
        var (cg, _, _, _) = await Gestor("dp-404");
        Assert.Equal(HttpStatusCode.NotFound, (await cg.PutAsJsonAsync(Ruta(99999999), Cuerpo(1))).StatusCode);
    }

    [Fact]
    public async Task Nueva_version_crea_pendiente_copia_vigente_registra_bitacora_y_el_segundo_da_409()
    {
        var (c, inst, usuario, d) = await Gestor("dp-nv");
        var clase = await Clase(d, inst, "dp-nv-c");
        var grado = await Grado(d, inst, "Lic", TipoCategoriaGrado.Profesional);
        long vigenteId;
        await using (var db = d.Admin())
        {
            var v = new DescripcionPuesto
            {
                InstitucionId = inst, ClasePuestoId = clase, Version = 1, Estado = EstadoDescripcionPuesto.Vigente, CodigoClase = "dp-nv-c",
                Proposito = "P1", ResultadosEsperados = "r", ImpactoGestion = "i", RelacionesTrabajo = "rt", ActivosEquipoMateriales = "a",
                IndependenciaFuncional = "if", MedioAmbiente = "m", PersonalACargo = "pc", CatalogoGradoAcademicoId = grado,
                Categoria = "Profesional", CreadoPor = usuario, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.DescripcionesPuesto.Add(v);
            await db.SaveChangesAsync();
            vigenteId = v.Id;
            db.ItemsDescripcionPuesto.Add(new ItemDescripcionPuesto { InstitucionId = inst, DescripcionPuestoId = v.Id, Tipo = TipoItemDescripcion.Experiencia, Orden = 1, Texto = "E1" });
            await db.SaveChangesAsync();
        }

        var r = await c.PostAsync(Ruta(clase) + "/nueva-version", null);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pendiente", j.GetProperty("estado").GetString());
        Assert.Equal(2, j.GetProperty("version").GetInt32());
        Assert.Equal("P1", j.GetProperty("proposito").GetString());
        Assert.Equal(1, j.GetProperty("items").GetArrayLength());

        // No toca la vigente.
        await using (var db = d.Admin())
        {
            Assert.Equal(EstadoDescripcionPuesto.Vigente, (await db.DescripcionesPuesto.SingleAsync(x => x.Id == vigenteId)).Estado);
            Assert.Equal(1, await db.Bitacora.CountAsync(b => b.InstitucionId == inst && b.Accion == "manual_puesto_nueva_version"));
        }

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync(Ruta(clase) + "/nueva-version", null)).StatusCode);

        // GET devuelve la version en curso (abierta) con items.
        var g = await c.GetFromJsonAsync<JsonElement>(Ruta(clase));
        Assert.Equal(2, g.GetProperty("version").GetInt32());
        Assert.Equal(1, g.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Nueva_version_sin_ninguna_descripcion_previa_da_409_y_get_sin_nada_404()
    {
        var (c, inst, _, d) = await Gestor("dp-vacio");
        var clase = await Clase(d, inst, "dp-vacio-c");
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(Ruta(clase))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync(Ruta(clase) + "/nueva-version", null)).StatusCode);
    }

    [Fact]
    public async Task Get_devuelve_la_vigente_si_no_hay_abierta()
    {
        var (c, inst, usuario, d) = await Gestor("dp-get");
        var clase = await Clase(d, inst, "dp-get-c");
        await using (var db = d.Admin())
        {
            db.DescripcionesPuesto.Add(new DescripcionPuesto { InstitucionId = inst, ClasePuestoId = clase, Version = 3, Estado = EstadoDescripcionPuesto.Vigente,
                CodigoClase = "x", Proposito = "V", CreadoPor = usuario, FechaCreacion = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var g = await c.GetFromJsonAsync<JsonElement>(Ruta(clase));
        Assert.Equal("Vigente", g.GetProperty("estado").GetString());
        Assert.Equal(3, g.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Rls_no_se_opera_sobre_clase_ni_grado_de_otra_institucion()
    {
        var (ca, ia, _, da) = await Gestor("dp-rls-a");
        var (cb, ib, _, db_) = await Gestor("dp-rls-b");
        var claseA = await Clase(da, ia, "dp-rls-ca");
        var gradoA = await Grado(da, ia, "GA", TipoCategoriaGrado.Profesional);
        var claseB = await Clase(db_, ib, "dp-rls-cb");
        Assert.Equal(HttpStatusCode.OK, (await ca.PutAsJsonAsync(Ruta(claseA), Cuerpo(gradoA))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(Ruta(claseA))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PutAsJsonAsync(Ruta(claseA), Cuerpo(gradoA))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PostAsync(Ruta(claseA) + "/nueva-version", null)).StatusCode);
        // B con grado de A: el grado no existe para B.
        Assert.Equal(HttpStatusCode.BadRequest, (await cb.PutAsJsonAsync(Ruta(claseB), Cuerpo(gradoA))).StatusCode);
    }

    private static async Task<long> Abierta(DatosTenant d, long inst, long clase, long usuario, long grado, EstadoDescripcionPuesto estado)
    {
        await using var db = d.Admin();
        var v = new DescripcionPuesto
        {
            InstitucionId = inst, ClasePuestoId = clase, Version = 1, Estado = estado, CodigoClase = "x", Proposito = "ORIG",
            ResultadosEsperados = "r", ImpactoGestion = "i", RelacionesTrabajo = "rt", ActivosEquipoMateriales = "a",
            IndependenciaFuncional = "if", MedioAmbiente = "m", PersonalACargo = "pc", CatalogoGradoAcademicoId = grado,
            Categoria = "Profesional", CreadoPor = usuario, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.DescripcionesPuesto.Add(v);
        await db.SaveChangesAsync();
        return v.Id;
    }

    [Fact]
    public async Task Put_sobre_version_pendiente_da_409_y_no_cambia_el_contenido()
    {
        var (c, inst, usuario, d) = await Gestor("dp-pend");
        var clase = await Clase(d, inst, "dp-pend-c");
        var grado = await Grado(d, inst, "Lic", TipoCategoriaGrado.Profesional);
        var id = await Abierta(d, inst, clase, usuario, grado, EstadoDescripcionPuesto.Pendiente);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync(Ruta(clase), Cuerpo(grado, proposito: "CAMBIADO"))).StatusCode);
        await using var db = d.Admin();
        Assert.Equal("ORIG", (await db.DescripcionesPuesto.SingleAsync(x => x.Id == id)).Proposito);
        Assert.Equal(1, await db.DescripcionesPuesto.CountAsync(x => x.ClasePuestoId == clase));
    }

    [Fact]
    public async Task Put_sobre_version_devuelta_si_edita()
    {
        var (c, inst, usuario, d) = await Gestor("dp-dev");
        var clase = await Clase(d, inst, "dp-dev-c");
        var grado = await Grado(d, inst, "Lic", TipoCategoriaGrado.Profesional);
        var id = await Abierta(d, inst, clase, usuario, grado, EstadoDescripcionPuesto.Devuelto);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync(Ruta(clase), Cuerpo(grado, proposito: "NUEVO"))).StatusCode);
        await using var db = d.Admin();
        var x = await db.DescripcionesPuesto.SingleAsync(v => v.Id == id);
        Assert.Equal("NUEVO", x.Proposito);
        Assert.Equal(EstadoDescripcionPuesto.Devuelto, x.Estado);
    }

    [Fact]
    public async Task Put_con_grado_inactivo_da_400()
    {
        var (c, inst, _, d) = await Gestor("dp-inact");
        var clase = await Clase(d, inst, "dp-inact-c");
        var grado = await Grado(d, inst, "Viejo", TipoCategoriaGrado.Profesional);
        await using (var db = d.Admin())
        {
            (await db.CatalogoGradosAcademicos.SingleAsync(g => g.Id == grado)).Activo = false;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta(clase), Cuerpo(grado))).StatusCode);
    }
}
