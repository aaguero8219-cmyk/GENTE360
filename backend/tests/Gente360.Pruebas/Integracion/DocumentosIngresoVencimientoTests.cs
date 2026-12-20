using Gente360.Dominio.Expediente;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Equipo;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Plazas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Alerta de vencimiento de documentos de ingreso (Inc 19): tipo venc_documento_ingreso, destino expediente.editar.</summary>
public class DocumentosIngresoVencimientoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 2);

    private async Task<int> Generar(long inst)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var gen = new GeneradorVencimientos(db, new EquipoConsulta(db, new PlazaRepositorio(db)),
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

    private static async Task<long> Doc(DatosTenant d, long inst, long personaId, DateOnly? vence, string estado = EstadoDocumentoIngreso.Registrado)
    {
        await using var db = d.Admin();
        var x = new DocumentoIngreso
        {
            InstitucionId = inst, PersonaId = personaId, Tipo = TipoDocumentoIngreso.HojaDelincuencia,
            FechaEmision = new DateOnly(2026, 11, 1), FechaVencimiento = vence, Estado = estado,
            FechaRegistro = DateTimeOffset.UtcNow,
        };
        db.DocumentosIngreso.Add(x);
        await db.SaveChangesAsync();
        return x.Id;
    }

    private static async Task<IReadOnlyList<Notificacion>> Notis(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.Notificaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Tipo == "venc_documento_ingreso").ToListAsync();
    }

    [Fact]
    public async Task Documento_por_vencer_avisa_a_expediente_editar_y_es_idempotente()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vdi-ok");
        var titular = await Persona(d, inst);
        var uRh = await d.UsuarioPoblacion(inst, "rh@vdi-ok.test", await Persona(d, inst), ("expediente", "editar"));
        var docId = await Doc(d, inst, titular, Hoy.AddDays(10));

        Assert.True(await Generar(inst) >= 1);
        var notis = await Notis(d, inst);
        Assert.Contains(notis, n => n.UsuarioId == uRh);
        Assert.All(notis, n => Assert.Contains(":15:", n.ClaveDedup));
        Assert.All(notis, n => Assert.Equal(docId.ToString(), n.EntidadId));
        Assert.All(notis, n => Assert.Equal("documento_ingreso", n.EntidadTipo));

        Assert.Equal(0, await Generar(inst));
    }

    [Fact]
    public async Task Vencido_anulado_o_lejano_no_avisan()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vdi-no");
        var titular = await Persona(d, inst);
        await d.UsuarioPoblacion(inst, "rh@vdi-no.test", await Persona(d, inst), ("expediente", "editar"));
        await Doc(d, inst, titular, Hoy.AddDays(-1));
        await Doc(d, inst, titular, Hoy.AddDays(10), EstadoDocumentoIngreso.Anulado);
        await Doc(d, inst, titular, Hoy.AddDays(40));
        await Doc(d, inst, titular, null);

        Assert.Equal(0, await Generar(inst));
        Assert.Empty(await Notis(d, inst));
    }
}
