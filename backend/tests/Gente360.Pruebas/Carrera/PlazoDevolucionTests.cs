using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27.1, entrega B: el plazo para corregir una solicitud devuelta lo define cada institucion (inicial 10 dias).</summary>
public class PlazoDevolucionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/carrera/parametros";
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

    private sealed record Inst(DatosTenant D, long Id, HttpClient Cfg, HttpClient Analista, long Persona)
    {
        public async Task<long> Solicitud()
        {
            await using var db = D.Admin();
            var s = new SolicitudCarrera { InstitucionId = Id, PersonaId = Persona, Tipo = TipoSolicitud.Ajuste, FechaRecibo = DateTimeOffset.UtcNow };
            db.Solicitudes.Add(s);
            await db.SaveChangesAsync();
            return s.Id;
        }
        public async Task<int> Devolver(long sol, int? dias = null)
        {
            var r = await Analista.PostAsJsonAsync($"/carrera/solicitudes/{sol}/devolver", new { motivo = "Falta algo", plazoDias = dias });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return DateOnly.Parse((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plazo").GetString()!).DayNumber - Hoy.DayNumber;
        }
        public Task<HttpResponseMessage> Fijar(int? dias) => Cfg.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico", plazoDevolucionDias = dias });
    }

    private async Task<Inst> Crear(string cod)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(cod);
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cod, Nombre = "N", PrimerApellido = "A",
            Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return new Inst(d, inst, d.Cliente(await d.Usuario(inst, $"c@{cod}.test", permisos: ("carrera", "configurar")), inst),
            d.Cliente(await d.Usuario(inst, $"a@{cod}.test", false, ("personas", "ver"), ("carrera", "gestionar")), inst), p.Id);
    }

    [Fact]
    public async Task Dos_instituciones_con_plazos_distintos()
    {
        var a = await Crear("plz-a");
        var b = await Crear("plz-b");
        Assert.Equal(10, await a.Devolver(await a.Solicitud())); // sin configurar: el valor inicial
        Assert.Equal(HttpStatusCode.OK, (await a.Fijar(5)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b.Fijar(20)).StatusCode);
        Assert.Equal(5, await a.Devolver(await a.Solicitud()));
        Assert.Equal(20, await b.Devolver(await b.Solicitud()));
        // Guardar sin enviarlo lo conserva.
        Assert.Equal(HttpStatusCode.OK, (await a.Fijar(null)).StatusCode);
        Assert.Equal(5, (await a.Cfg.GetFromJsonAsync<JsonElement>(Ruta)).GetProperty("plazoDevolucionDias").GetInt32());
        // La bitacora guarda el valor anterior y el nuevo.
        Assert.Equal(HttpStatusCode.OK, (await a.Fijar(7)).StatusCode);
        await using var db = a.D.Admin();
        var ult = await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == a.Id && x.Accion == "carrera_parametros_guardados").OrderByDescending(x => x.Id).FirstAsync();
        Assert.Contains("plazoDevolucion=5", ult.ValorAnterior);
        Assert.Contains("plazoDevolucion=7", ult.ValorNuevo);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(91)]
    public async Task Rechaza_0_y_91(int dias)
    {
        var i = await Crear("plz-r" + dias);
        Assert.Equal(HttpStatusCode.BadRequest, (await i.Fijar(dias)).StatusCode);
        // La base tampoco lo acepta (0 se prueba con SQL: EF lo cambiaria por el valor por defecto).
        await using var db = i.D.Admin();
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO parametros_carrera (institucion_id, modo_activacion, dias_aviso, fecha_corte_ley_9635, meses_validez_salario_referencia, plazo_devolucion_dias) VALUES ({i.Id}, 'Inactivo', '{{30}}', '2018-12-04', 6, {dias})"));
    }

    [Fact]
    public async Task Ajuste_por_caso_y_ya_devueltas_no_cambian()
    {
        var i = await Crear("plz-caso");
        await i.Fijar(8);
        var primera = await i.Solicitud();
        Assert.Equal(8, await i.Devolver(primera));
        Assert.Equal(15, await i.Devolver(await i.Solicitud(), 15));
        await i.Fijar(30);
        await using var db = i.D.Admin();
        Assert.Equal(Hoy.AddDays(8), (await db.Solicitudes.AsNoTracking().SingleAsync(s => s.Id == primera)).PlazoDevolucion);
    }
}
