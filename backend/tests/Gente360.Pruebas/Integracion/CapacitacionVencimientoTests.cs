using Gente360.Dominio.Equipo;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Infraestructura.Equipo;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Plazas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Inc 23: aviso de vencimiento de capacitaciones (Capacitacion.FechaVencimiento), espejo de venc_certificacion.</summary>
public class CapacitacionVencimientoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 2);

    private async Task<int> Generar(long inst)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var equipo = new EquipoConsulta(db, new PlazaRepositorio(db));
        var gen = new GeneradorVencimientos(db, equipo,
            new NotificacionRepositorio(db), new EntregaRepositorio(db), new ResolutorDestinatarios(db));
        return await gen.GenerarVencimientosAsync(inst, Hoy);
    }

    private static async Task<long> Persona(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula,
            NumeroIdentificacion = "ID-" + Guid.NewGuid().ToString("N")[..10],
            Nombre = "Nombre", PrimerApellido = "Apellido", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Capacitacion(DatosTenant d, long inst, long personaId, DateOnly? vence)
    {
        await using var db = d.Admin();
        var c = new Capacitacion
        {
            InstitucionId = inst, PersonaId = personaId, Nombre = "Curso", Modalidad = ModalidadCapacitacion.Participacion,
            Horas = 8, FechaInicio = new DateOnly(2026, 1, 1), FechaVencimiento = vence,
            EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Capacitaciones.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    private static async Task<List<Gente360.Dominio.Notificaciones.Notificacion>> Notis(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.Notificaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Tipo == "venc_capacitacion").ToListAsync();
    }

    [Fact]
    public async Task Capacitacion_con_vencimiento_en_ventana_avisa_a_persona_y_RH()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vcap-ok");
        var titular = await Persona(d, inst);
        var uTitular = await d.UsuarioPoblacion(inst, "titular@vcap-ok.test", titular);
        var uRh = await d.UsuarioPoblacion(inst, "rh@vcap-ok.test", await Persona(d, inst), ("personas", "ver.todas"));
        var id = await Capacitacion(d, inst, titular, Hoy.AddDays(15));

        Assert.Equal(2, await Generar(inst));
        var notis = await Notis(d, inst);
        Assert.Equal(2, notis.Count);
        Assert.All(notis, n => Assert.Equal("capacitacion", n.EntidadTipo));
        Assert.All(notis, n => Assert.Equal(id.ToString(), n.EntidadId));
        Assert.All(notis, n => Assert.Contains($"venc:venc_capacitacion:{id}:15:", n.ClaveDedup));
        Assert.Contains(notis, n => n.UsuarioId == uTitular);
        Assert.Contains(notis, n => n.UsuarioId == uRh);
    }

    [Fact]
    public async Task Capacitacion_sin_FechaVencimiento_no_avisa()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vcap-null");
        var titular = await Persona(d, inst);
        await d.UsuarioPoblacion(inst, "titular@vcap-null.test", titular);
        await Capacitacion(d, inst, titular, null);

        Assert.Equal(0, await Generar(inst));
        Assert.Empty(await Notis(d, inst));
    }
}
