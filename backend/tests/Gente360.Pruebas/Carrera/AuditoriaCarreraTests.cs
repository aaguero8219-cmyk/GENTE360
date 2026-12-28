using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Seguridad;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 11: bitacora con valor anterior y nuevo; acciones de carrera acotadas a la institucion.</summary>
public class AuditoriaCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Bitacora_guarda_valor_anterior_y_nuevo()
    {
        var ctx = new ContextoPrueba { InstitucionId = 311 + Random.Shared.Next(1000, 90000) };
        var accion = "carrera_prueba_" + Guid.NewGuid().ToString("N");
        await new BitacoraServicio(new FabricaContextoPrueba(pg, ctx), ctx, new UsuarioActualPrueba())
            .Registrar(accion, "reconocimiento_carrera", "7", "{\"sinVencimiento\":false}", "{\"sinVencimiento\":true}");

        await using var db = pg.CrearContextoApp(ctx);
        var fila = Assert.Single(await db.Bitacora.Where(b => b.Accion == accion).ToListAsync());
        Assert.Equal("{\"sinVencimiento\":false}", fila.ValorAnterior);
        Assert.Equal("{\"sinVencimiento\":true}", fila.ValorNuevo);
    }

    [Fact]
    public async Task Marcador_de_carrera_fuera_de_alcance_devuelve_no_encontrado()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("aud-a");
        var b = await d.Institucion("aud-b");
        long id;
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = a, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1-3333-aud",
                Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2010, 1, 1), FechaBaseAntiguedad = new DateOnly(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            var r = new ReglaCarrera { InstitucionId = a, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2010, 1, 1) };
            db.Personas.Add(p);
            db.ReglasCarrera.Add(r);
            await db.SaveChangesAsync();
            var rec = new ReconocimientoCarrera
            {
                InstitucionId = a, PersonaId = p.Id, AtestadoTipo = "GradoAcademico", AtestadoId = 1, Origen = OrigenReconocimiento.Local,
                Puntos = 6m, Rige = new(2015, 5, 1), ReglaAplicadaId = r.Id, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
            };
            db.Reconocimientos.Add(rec);
            await db.SaveChangesAsync();
            id = rec.Id;
        }

        await using var db2 = d.Admin();
        var marcador = new MarcadorSinVencimientoCarrera(db2);
        var hoy = new DateOnly(2026, 12, 25);
        var ajeno = await marcador.MarcarAsync(b, id, "R-1", 1, hoy, default);
        Assert.Equal(ResultadoMarcaSinVencimiento.NoEncontrado, ajeno.Resultado);
        var inexistente = await marcador.MarcarAsync(a, long.MaxValue, "R-1", 1, hoy, default);
        Assert.Equal(ResultadoMarcaSinVencimiento.NoEncontrado, inexistente.Resultado);
    }

    private const string RutaRec = "/carrera/reconocimientos";

    [Fact]
    public async Task Accion_de_carrera_fuera_de_alcance_devuelve_no_encontrado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("aud-http");
        var u = await d.Usuario(inst, "g@aud-http.test", permisos: ("carrera", "gestionar"));
        var c = d.Cliente(u, inst);
        var r = await c.PostAsJsonAsync($"{RutaRec}/{long.MaxValue}/marcar-sin-vencimiento", new { normaSustento = "R-1", documentoSustentoId = 1 });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    private async Task<(HttpClient c, long inst, long recId, DatosTenant d)> Escenario(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, $"g@{codigo}.test", false, ("personas", "ver"), ("carrera", "gestionar"));
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1-4444-" + codigo,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2010, 1, 1), FechaBaseAntiguedad = new DateOnly(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        var r = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2010, 1, 1) };
        db.Personas.Add(p);
        db.ReglasCarrera.Add(r);
        await db.SaveChangesAsync();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = p.Id, Puesto = "P", Clase = "C", Jornada = "T", Condicion = Condicion.Propiedad,
            VigenciaDesde = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        });
        var rec = new ReconocimientoCarrera
        {
            InstitucionId = inst, PersonaId = p.Id, AtestadoTipo = "GradoAcademico", AtestadoId = 1, Origen = OrigenReconocimiento.Local,
            Puntos = 6m, Rige = new(2015, 5, 1), ReglaAplicadaId = r.Id, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
        };
        db.Reconocimientos.Add(rec);
        await db.SaveChangesAsync();
        return (d.Cliente(u, inst), inst, rec.Id, d);
    }

    private static async Task<long> Documento(DatosTenant d, long inst, long reconocimientoId)
    {
        await using var db = d.Admin();
        var persona = await db.Reconocimientos.Where(r => r.Id == reconocimientoId).Select(r => r.PersonaId).SingleAsync();
        await ComprobantePruebas.SembrarAsync(db, inst, persona, 1);
        return await db.Documentos.Where(x => x.PersonaId == persona).Select(x => x.Id).FirstAsync();
    }

    [Fact]
    public async Task Sin_vencimiento_registra_el_estado_real_antes_y_despues()
    {
        var (c, inst, id, d) = await Escenario("aud-sv");
        var doc = await Documento(d, inst, id);
        // Estado previo REAL distinto del default: ya estaba en revision.
        await using (var db = d.Admin())
        {
            var rec = await db.Reconocimientos.SingleAsync(x => x.Id == id);
            rec.SinVencimientoEnRevision = true;
            await db.SaveChangesAsync();
        }
        var resp = await c.PostAsJsonAsync($"{RutaRec}/{id}/marcar-sin-vencimiento", new { normaSustento = "Resoluci\u00f3n DG-1", documentoSustentoId = doc });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        await using var db2 = d.Admin();
        var fila = await db2.Bitacora.AsNoTracking().SingleAsync(b => b.InstitucionId == inst && b.Entidad == "reconocimiento_carrera" && b.EntidadId == id.ToString());
        Assert.Equal("carrera_sin_vencimiento_marcado", fila.Accion);
        Assert.Equal("sinVencimiento=false;enRevision=true", fila.ValorAnterior);
        Assert.Equal("sinVencimiento=true;enRevision=false", fila.ValorNuevo);
    }

    [Fact]
    public async Task Sin_vencimiento_rechazado_no_escribe_bitacora_de_exito()
    {
        var (c, inst, id, d) = await Escenario("aud-sv-no");
        var resp = await c.PostAsJsonAsync($"{RutaRec}/{id}/marcar-sin-vencimiento", new { normaSustento = (string?)null, documentoSustentoId = await Documento(d, inst, id) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        // Inc 27.1: el sustento debe estar en el expediente de la persona, y quien no la tiene en su alcance no llega al punto.
        var inventado = await c.PostAsJsonAsync($"{RutaRec}/{id}/marcar-sin-vencimiento", new { normaSustento = "R", documentoSustentoId = 999999 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, inventado.StatusCode);
        Assert.Equal("documentoSustentoId", (await inventado.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("campo").GetString());
        var sinAlcance = d.Cliente(await d.Usuario(inst, "x@aud-sv-no.test", permisos: ("carrera", "gestionar")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await sinAlcance.PostAsJsonAsync($"{RutaRec}/{id}/marcar-sin-vencimiento", new { normaSustento = "R", documentoSustentoId = 1 })).StatusCode);
        await using var db = d.Admin();
        Assert.False(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.EntidadId == id.ToString()));
    }

    [Fact]
    public async Task Regla_modificada_registra_cambios_en_campos_antes_omitidos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("aud-regla");
        var u = await d.Usuario(inst, "c@aud-regla.test", permisos: ("carrera", "configurar"));
        var c = d.Cliente(u, inst);
        object Cuerpo(string norma, decimal horas) => new
        {
            regimen = "ServicioCivil", tipoAtestado = "Aprovechamiento", puntosPorUnidad = 1m, horasPorPunto = horas, maxPuntosPorActividad = 5m,
            topeTotalCapacitacion = 40m, aniosVigencia = 5, norma, vigenteDesde = "2024-01-01"
        };
        var creada = await (await c.PostAsJsonAsync("/carrera/reglas", Cuerpo("Norma A", 40m))).Content.ReadFromJsonAsync<JsonElement>();
        var id = creada.GetProperty("id").GetInt64();
        // Solo cambian norma y horasPorPunto (antes omitidos del snapshot).
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/carrera/reglas/{id}", Cuerpo("Norma B", 20m))).StatusCode);

        await using var db = d.Admin();
        var fila = await db.Bitacora.AsNoTracking().SingleAsync(b => b.InstitucionId == inst && b.Accion == "carrera_regla_modificada" && b.EntidadId == id.ToString());
        Assert.NotEqual(fila.ValorAnterior, fila.ValorNuevo);
        Assert.Contains("norma=Norma A", fila.ValorAnterior);
        Assert.Contains("norma=Norma B", fila.ValorNuevo);
        Assert.Contains("horasPorPunto=40", fila.ValorAnterior);
        Assert.Contains("horasPorPunto=20", fila.ValorNuevo);
    }
}
