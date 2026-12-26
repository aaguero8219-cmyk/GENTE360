using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 21: configuracion de la cadena de aprobacion (reusa los tipos de Acciones de Personal) y avisos; la solicitud congela su cadena.</summary>
public class ConfiguracionAprobacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/carrera/parametros";

    private static async Task<long> Tipo(DatosTenant d, long inst, string nombre)
    {
        await using var db = d.Admin();
        var t = new TipoAprobacion { InstitucionId = inst, Nombre = nombre, Activo = true };
        db.TiposAprobacion.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private async Task<(HttpClient c, long inst, DatosTenant d)> Configurador(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, $"c@{codigo}.test", permisos: ("carrera", "configurar"));
        return (d.Cliente(u, inst), inst, d);
    }

    [Fact]
    public async Task Config_reutiliza_tipos_de_aprobacion_existentes()
    {
        var (c, inst, d) = await Configurador("cap-tipo");
        var otra = await d.Institucion("cap-tipo-otra");
        var propio = await Tipo(d, inst, "Carrera");
        var ajeno = await Tipo(d, otra, "Ajeno");

        var ok = await c.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico", tipoAprobacionId = propio });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(propio, (await c.GetFromJsonAsync<JsonElement>(Ruta)).GetProperty("tipoAprobacionId").GetInt64());

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico", tipoAprobacionId = 9999999L })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico", tipoAprobacionId = ajeno })).StatusCode);
        Assert.Equal(propio, (await c.GetFromJsonAsync<JsonElement>(Ruta)).GetProperty("tipoAprobacionId").GetInt64());
    }

    [Fact]
    public async Task Avisos_por_defecto_180_90_30()
    {
        var (c, _, _) = await Configurador("cap-avi");
        var dias = (await c.GetFromJsonAsync<JsonElement>(Ruta)).GetProperty("diasAviso").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        Assert.Equal(new[] { 180, 90, 30 }, dias);
        // Guardar sin diasAviso conserva el valor por defecto.
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico" })).StatusCode);
        dias = (await c.GetFromJsonAsync<JsonElement>(Ruta)).GetProperty("diasAviso").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        Assert.Equal(new[] { 180, 90, 30 }, dias);
    }

    [Fact]
    public async Task Solicitud_en_tramite_conserva_la_cadena_original()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cap-cong");
        var a = await Tipo(d, inst, "Cadena A");
        var b = await Tipo(d, inst, "Cadena B");
        long persona, curso;
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "9-1", Nombre = "N", PrimerApellido = "A",
                Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;
            var cu = new Capacitacion { InstitucionId = inst, PersonaId = persona, Nombre = "Curso", Modalidad = ModalidadCapacitacion.Participacion, Horas = 8, FechaInicio = new(2026, 1, 1), EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow };
            db.Capacitaciones.Add(cu);
            await db.SaveChangesAsync();
            curso = cu.Id;
        }
        var cfg = d.Cliente(await d.Usuario(inst, "c@cap-cong.test", permisos: ("carrera", "configurar")), inst);
        var sol = d.Cliente(await d.UsuarioPoblacion(inst, "s@cap-cong.test", persona), inst);

        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico", tipoAprobacionId = a })).StatusCode);
        var r = await sol.PostAsJsonAsync("/carrera/solicitudes", new { tipo = "Ajuste", atestados = new[] { new { tipo = "Capacitacion", id = curso } } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        // La configuracion cambia despues: la solicitud en tramite no se altera.
        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico", tipoAprobacionId = b })).StatusCode);
        await using var adm = d.Admin();
        Assert.Equal(a, (await adm.Solicitudes.AsNoTracking().SingleAsync(s => s.Id == id)).TipoAprobacionId);
    }
}
