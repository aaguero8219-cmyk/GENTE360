using Gente360.Dominio.Constancias;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Constancias;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Solicitud de constancia oficial (Inc 14) ejercida con el rol de la app (RLS real).</summary>
public class ConstanciaOficialRepoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> Persona(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "co-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static SolicitudConstanciaOficial Nueva(long inst, long persona, TipoConstancia tipo = TipoConstancia.Laboral) => new()
    {
        InstitucionId = inst, PersonaId = persona, Tipo = tipo, SolicitadaPor = 7, FechaSolicitud = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Rls_aisla_las_solicitudes_de_otra_institucion_sin_filtro_de_aplicacion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("co-a");
        var b = await d.Institucion("co-b");
        var pa = await Persona(d, a, "rls-a");
        var pb = await Persona(d, b, "rls-b");
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            await new SolicitudConstanciaOficialRepositorio(dbA).CrearSolicitadaAsync(Nueva(a, pa), 1);
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
            await new SolicitudConstanciaOficialRepositorio(dbB).CrearSolicitadaAsync(Nueva(b, pb), 1);

        await using var lector = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a });
        var vistas = await lector.SolicitudesConstanciaOficial.AsNoTracking().ToListAsync();
        Assert.NotEmpty(vistas);
        Assert.All(vistas, x => Assert.Equal(a, x.InstitucionId));
        Assert.DoesNotContain(vistas, x => x.PersonaId == pb);
    }

    [Fact]
    public async Task Segunda_pendiente_del_mismo_persona_y_tipo_lanza_duplicada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("co-dup");
        var p = await Persona(d, inst, "dup");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudConstanciaOficialRepositorio(db);
        await repo.CrearSolicitadaAsync(Nueva(inst, p), 7);

        await using var db2 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        await Assert.ThrowsAsync<ConstanciaOficialDuplicadaException>(() =>
            new SolicitudConstanciaOficialRepositorio(db2).CrearSolicitadaAsync(Nueva(inst, p), 7));
    }

    [Fact]
    public async Task Otro_tipo_u_otra_persona_u_otra_institucion_no_chocan()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("co-ok-a");
        var b = await d.Institucion("co-ok-b");
        var p1 = await Persona(d, a, "ok1");
        var p2 = await Persona(d, a, "ok2");
        var pb = await Persona(d, b, "ok3");
        await using var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a });
        var repo = new SolicitudConstanciaOficialRepositorio(dbA);
        await repo.CrearSolicitadaAsync(Nueva(a, p1, TipoConstancia.Laboral), 1);
        await repo.CrearSolicitadaAsync(Nueva(a, p1, TipoConstancia.Salarial), 1);
        await repo.CrearSolicitadaAsync(Nueva(a, p2, TipoConstancia.Laboral), 1);
        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        await new SolicitudConstanciaOficialRepositorio(dbB).CrearSolicitadaAsync(Nueva(b, pb, TipoConstancia.Laboral), 1);
    }

    [Fact]
    public async Task Tras_resolver_la_pendiente_se_puede_solicitar_de_nuevo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("co-reabre");
        var p = await Persona(d, inst, "reabre");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudConstanciaOficialRepositorio(db);
        var s = Nueva(inst, p);
        await repo.CrearSolicitadaAsync(s, 7);
        Assert.True(await repo.RechazarAsync(inst, s.Id, 2, "datos incompletos"));
        await repo.CrearSolicitadaAsync(Nueva(inst, p), 7);
    }

    [Fact]
    public async Task Crear_escribe_bitacora_y_aparece_en_bandeja_y_en_mis()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("co-crear");
        var p = await Persona(d, inst, "crear");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudConstanciaOficialRepositorio(db);
        var s = Nueva(inst, p);
        await repo.CrearSolicitadaAsync(s, 7);

        Assert.Equal(EstadoConstanciaOficial.Solicitada, (await repo.ObtenerAsync(inst, s.Id))!.Estado);
        var bandeja = await repo.BandejaAsync(inst);
        var fila = Assert.Single(bandeja.Where(x => x.Solicitud.Id == s.Id));
        Assert.Equal("Ncrear A", fila.Nombre); // join con Persona: Nombre + apellidos
        Assert.Contains(await repo.MisAsync(inst, p), x => x.Id == s.Id);
        Assert.Empty(await repo.MisAsync(inst, p + 99999));

        await using var admin = d.Admin();
        var bit = await admin.Bitacora.SingleAsync(x => x.InstitucionId == inst
            && x.Entidad == "solicitudconstanciaoficial" && x.EntidadId == s.Id.ToString());
        Assert.Equal("constancia_oficial_solicitada", bit.Accion);
        Assert.Equal(7, bit.UsuarioId);
    }

    [Fact]
    public async Task Transiciones_solicitada_enfirma_firmada_persisten_con_bitacora_y_salen_de_la_bandeja()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("co-trans");
        var p = await Persona(d, inst, "trans");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudConstanciaOficialRepositorio(db);
        var s = Nueva(inst, p);
        await repo.CrearSolicitadaAsync(s, 7);

        Assert.True(await repo.MarcarEnFirmaAsync(inst, s.Id, 55, 3));
        var enFirma = (await repo.ObtenerAsync(inst, s.Id))!;
        Assert.Equal(EstadoConstanciaOficial.EnFirma, enFirma.Estado);
        Assert.Equal(55, enFirma.SolicitudFirmaId);
        Assert.Equal(3, enFirma.EmitidaPor);
        Assert.DoesNotContain(await repo.BandejaAsync(inst), x => x.Solicitud.Id == s.Id);
        // No se puede volver a enviar a firma ni firmar sin pasar por EnFirma.
        Assert.False(await repo.MarcarEnFirmaAsync(inst, s.Id, 56, 3));

        var fecha = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        Assert.True(await repo.MarcarFirmadaAsync(inst, s.Id, 99, fecha));
        var firmada = (await repo.ObtenerAsync(inst, s.Id))!;
        Assert.Equal(EstadoConstanciaOficial.Firmada, firmada.Estado);
        Assert.Equal(99, firmada.DocumentoFirmadoId);
        Assert.Equal(fecha, firmada.FechaFirma);
        // Terminal: no se rechaza ni se re-firma.
        Assert.False(await repo.RechazarAsync(inst, s.Id, 2, "tarde"));
        Assert.False(await repo.MarcarFirmadaAsync(inst, s.Id, 100, fecha));

        await using var admin = d.Admin();
        var acciones = await admin.Bitacora.Where(x => x.InstitucionId == inst && x.Entidad == "solicitudconstanciaoficial"
            && x.EntidadId == s.Id.ToString()).Select(x => x.Accion).ToListAsync();
        Assert.Contains("constancia_oficial_solicitada", acciones);
        Assert.Contains("constancia_oficial_en_firma", acciones);
        Assert.Contains("constancia_oficial_firmada", acciones);
    }

    [Fact]
    public async Task Rechazar_guarda_motivo_y_bitacora_y_marcar_inexistente_o_ajena_devuelve_false()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("co-rech-a");
        var b = await d.Institucion("co-rech-b");
        var p = await Persona(d, a, "rech");
        long id;
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            var repo = new SolicitudConstanciaOficialRepositorio(dbA);
            var s = Nueva(a, p);
            await repo.CrearSolicitadaAsync(s, 7);
            id = s.Id;
            Assert.True(await repo.RechazarAsync(a, id, 2, "sin nombramiento"));
            var r = (await repo.ObtenerAsync(a, id))!;
            Assert.Equal(EstadoConstanciaOficial.Rechazada, r.Estado);
            Assert.Equal("sin nombramiento", r.MotivoRechazo);
        }
        await using var admin = d.Admin();
        var bit = await admin.Bitacora.SingleAsync(x => x.InstitucionId == a && x.Accion == "constancia_oficial_rechazada"
            && x.EntidadId == id.ToString());
        Assert.Equal(2, bit.UsuarioId);

        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        var repoB = new SolicitudConstanciaOficialRepositorio(dbB);
        Assert.False(await repoB.RechazarAsync(b, id, 2, "x"));
        Assert.False(await repoB.MarcarEnFirmaAsync(b, id, 1, 1));
        Assert.Null(await repoB.ObtenerAsync(b, id));
    }
}
