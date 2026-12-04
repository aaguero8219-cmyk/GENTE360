using Gente360.Dominio.Firma;
using Gente360.Infraestructura.Firma;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Solicitud de firma (Inc 14) ejercida con el rol de la app (RLS real).</summary>
public class SolicitudFirmaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static SolicitudFirma Nueva(long inst, string referencia) => new()
    {
        InstitucionId = inst, Tipo = TipoFirma.ConstanciaOficial, ReferenciaExterna = referencia,
        FirmantesJson = "[{\"nombre\":\"Ana\"}]", EntidadTipo = "constancia", EntidadId = 10,
        FechaCreacion = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Rls_aisla_las_solicitudes_de_otra_institucion_sin_filtro_de_aplicacion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("firma-a");
        var b = await d.Institucion("firma-b");
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            await new SolicitudFirmaRepositorio(dbA).CrearEnviadaAsync(Nueva(a, "REF-RLS-A"), 1);
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
            await new SolicitudFirmaRepositorio(dbB).CrearEnviadaAsync(Nueva(b, "REF-RLS-B"), 1);

        await using var lector = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a });
        var vistas = await lector.SolicitudesFirma.AsNoTracking().ToListAsync();
        Assert.All(vistas, x => Assert.Equal(a, x.InstitucionId));
        Assert.DoesNotContain(vistas, x => x.ReferenciaExterna == "REF-RLS-B");
        Assert.Contains(vistas, x => x.ReferenciaExterna == "REF-RLS-A");
    }

    [Fact]
    public async Task La_referencia_repetida_en_la_misma_institucion_viola_el_indice_unico()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("firma-dup");
        await using (var db1 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await new SolicitudFirmaRepositorio(db1).CrearEnviadaAsync(Nueva(inst, "REF-DUP"), 1);
        await using var db2 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            new SolicitudFirmaRepositorio(db2).CrearEnviadaAsync(Nueva(inst, "REF-DUP"), 1));
        Assert.Contains("23505", ex.ToString());
    }

    [Fact]
    public async Task La_misma_referencia_en_otra_institucion_es_valida()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("firma-x1");
        var b = await d.Institucion("firma-x2");
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            await new SolicitudFirmaRepositorio(dbA).CrearEnviadaAsync(Nueva(a, "REF-COMUN"), 1);
        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        await new SolicitudFirmaRepositorio(dbB).CrearEnviadaAsync(Nueva(b, "REF-COMUN"), 1);
    }

    [Fact]
    public async Task Crear_y_buscar_por_referencia_escribe_bitacora()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("firma-crear");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudFirmaRepositorio(db);
        var s = Nueva(inst, "REF-CREAR");
        await repo.CrearEnviadaAsync(s, 5);

        var leida = (await repo.PorReferenciaAsync(inst, "REF-CREAR"))!;
        Assert.Equal(s.Id, leida.Id);
        Assert.Equal(EstadoFirma.Enviada, leida.Estado);
        Assert.Null(await repo.PorReferenciaAsync(inst, "NO-EXISTE"));

        await using var admin = d.Admin();
        var bit = await admin.Bitacora.SingleAsync(x => x.InstitucionId == inst
            && x.Entidad == "solicitudfirma" && x.EntidadId == s.Id.ToString());
        Assert.Equal("firma_enviada", bit.Accion);
        Assert.Equal(5, bit.UsuarioId);
    }

    [Fact]
    public async Task Marcar_firmada_persiste_estado_documento_evento_y_bitacora()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("firma-ok");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudFirmaRepositorio(db);
        var s = Nueva(inst, "REF-OK");
        await repo.CrearEnviadaAsync(s, 1);
        var evento = Guid.NewGuid();

        Assert.True(await repo.MarcarFirmadaAsync(inst, s.Id, 99, evento));

        await using var db2 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var leida = await db2.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.Id == s.Id);
        Assert.Equal(EstadoFirma.Firmada, leida.Estado);
        Assert.Equal(99, leida.DocumentoFirmadoId);
        Assert.Equal(evento, leida.EventoId);
        Assert.NotNull(leida.FechaCierre);

        await using var admin = d.Admin();
        Assert.True(await admin.Bitacora.AnyAsync(x => x.InstitucionId == inst
            && x.Entidad == "solicitudfirma" && x.EntidadId == s.Id.ToString() && x.Accion == "firma_completada"));
    }

    [Fact]
    public async Task Marcar_no_completada_y_cancelada_persisten_con_bitacora()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("firma-nc");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudFirmaRepositorio(db);
        var s1 = Nueva(inst, "REF-NC");
        var s2 = Nueva(inst, "REF-CAN");
        await repo.CrearEnviadaAsync(s1, 1);
        await repo.CrearEnviadaAsync(s2, 1);
        var evento = Guid.NewGuid();

        Assert.True(await repo.MarcarNoCompletadaAsync(inst, s1.Id, evento));
        Assert.True(await repo.MarcarCanceladaAsync(inst, s2.Id, 8));

        Assert.Equal(EstadoFirma.NoCompletada, (await repo.ObtenerAsync(inst, s1.Id))!.Estado);
        Assert.Equal(evento, (await repo.ObtenerAsync(inst, s1.Id))!.EventoId);
        Assert.Equal(EstadoFirma.Cancelada, (await repo.ObtenerAsync(inst, s2.Id))!.Estado);

        await using var admin = d.Admin();
        Assert.True(await admin.Bitacora.AnyAsync(x => x.InstitucionId == inst && x.Accion == "firma_no_completada"));
        var can = await admin.Bitacora.SingleAsync(x => x.InstitucionId == inst && x.Accion == "firma_cancelada");
        Assert.Equal(8, can.UsuarioId);
    }

    [Fact]
    public async Task Marcar_una_solicitud_inexistente_o_de_otra_institucion_devuelve_false()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("firma-ne-a");
        var b = await d.Institucion("firma-ne-b");
        long id;
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            var s = Nueva(a, "REF-NE");
            await new SolicitudFirmaRepositorio(dbA).CrearEnviadaAsync(s, 1);
            id = s.Id;
        }
        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        Assert.False(await new SolicitudFirmaRepositorio(dbB).MarcarFirmadaAsync(b, id, 1, Guid.NewGuid()));
    }

    [Fact]
    public async Task Cerrar_una_solicitud_ya_terminal_devuelve_false_y_no_la_reescribe()
    {
        // Guard de estado dentro de la transaccion (anti-doble-cierre): solo se cierra desde Enviada.
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("firma-guard");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudFirmaRepositorio(db);
        var s = Nueva(inst, "REF-GUARD");
        await repo.CrearEnviadaAsync(s, 1);
        var evento1 = Guid.NewGuid();

        Assert.True(await repo.MarcarFirmadaAsync(inst, s.Id, 99, evento1));
        // Segundo cierre (evento distinto, o No-Completada): rebota en el guard -> false, sin reescribir.
        Assert.False(await repo.MarcarFirmadaAsync(inst, s.Id, 123, Guid.NewGuid()));
        Assert.False(await repo.MarcarNoCompletadaAsync(inst, s.Id, Guid.NewGuid()));

        await using var db2 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var leida = await db2.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.Id == s.Id);
        Assert.Equal(EstadoFirma.Firmada, leida.Estado);
        Assert.Equal(99, leida.DocumentoFirmadoId);
        Assert.Equal(evento1, leida.EventoId);
    }
}
