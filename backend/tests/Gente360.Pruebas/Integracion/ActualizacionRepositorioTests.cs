using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Actualizaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Expediente;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Repos de actualizacion de datos ejercidos con el rol de la app (RLS real).</summary>
public class ActualizacionRepositorioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<(long Unidad, long Persona)> Sembrar(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + sufijo, Nombre = "U" + sufijo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "act-" + sufijo,
            Nombre = "Ana", PrimerApellido = "Mora", SegundoApellido = "Vega", FechaNacimiento = new DateOnly(1990, 5, 20),
            Estado = EstadoPersona.Activo, UnidadId = u.Id,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return (u.Id, p.Id);
    }

    private static SolicitudActualizacionDatos Sol(long inst, long persona, string cambios = "{\"Nombre\":\"Pedro\"}",
        string anteriores = "{\"nombre\":\"Ana\"}", DateTimeOffset? creada = null) => new()
    {
        InstitucionId = inst, PersonaId = persona, CambiosJson = cambios, ValoresAnterioresJson = anteriores,
        Justificacion = "cambio", SolicitadoPor = 1, FechaCreacion = creada ?? DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task CrearAsync_guarda_solicitada_con_snapshot_y_bitacora()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("act-crear");
        var (_, persona) = await Sembrar(datos, inst, "crear");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudActualizacionRepositorio(db);

        var s = Sol(inst, persona, "{\"Nombre\":\"Pedro\"}", "{\"nombre\":\"Ana\"}");
        await repo.CrearAsync(s, 7);
        Assert.True(s.Id > 0);

        var guardada = (await repo.ObtenerAsync(inst, s.Id))!;
        Assert.Equal(EstadoSolicitudActualizacion.Solicitada, guardada.Estado);
        Assert.Contains("Pedro", guardada.CambiosJson);
        Assert.Contains("Ana", guardada.ValoresAnterioresJson);
        Assert.True(await repo.HayPendienteAsync(inst, persona));

        await using var admin = datos.Admin();
        var bit = await admin.Bitacora.SingleAsync(x => x.InstitucionId == inst
            && x.Entidad == "solicitudactualizaciondatos" && x.EntidadId == s.Id.ToString());
        Assert.Equal("actualizacion_solicitada", bit.Accion);
        Assert.Equal(7, bit.UsuarioId);
    }

    [Fact]
    public async Task Una_segunda_solicitada_para_la_misma_persona_viola_el_indice()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("act-dup");
        var (_, persona) = await Sembrar(datos, inst, "dup");

        await using (var db1 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await new SolicitudActualizacionRepositorio(db1).CrearAsync(Sol(inst, persona), 1);

        await using var db2 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo2 = new SolicitudActualizacionRepositorio(db2);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => repo2.CrearAsync(Sol(inst, persona), 1));
        Assert.Contains("23505", ex.ToString());
    }

    [Fact]
    public async Task Bandeja_solo_devuelve_solicitadas_y_respeta_el_alcance()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("act-ban");
        var (u1, p1) = await Sembrar(datos, inst, "ban1");
        var (u2, p2) = await Sembrar(datos, inst, "ban2");
        var t0 = DateTimeOffset.UtcNow.AddHours(-3);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudActualizacionRepositorio(db);

        // p1: una resuelta (no entra a bandeja) + una pendiente.
        var solA = Sol(inst, p1, creada: t0);
        await repo.CrearAsync(solA, 1);
        solA.Estado = EstadoSolicitudActualizacion.Aprobada;
        await repo.ResolverAsync(solA, "actualizacion_aprobada", 2);
        var solB = Sol(inst, p1, creada: t0.AddHours(1));
        await repo.CrearAsync(solB, 1);
        // p2: una pendiente.
        var solC = Sol(inst, p2, creada: t0.AddHours(2));
        await repo.CrearAsync(solC, 1);

        var (todas, totalTodas) = await repo.BandejaAsync(inst, AlcanceVisible.Total, 1, 20);
        Assert.Equal(2, totalTodas);
        Assert.Equal([solB.Id, solC.Id], todas.Select(x => x.Id).ToArray());

        var (soloU1, tU1) = await repo.BandejaAsync(inst, new AlcanceVisible(new HashSet<long> { u1 }), 1, 20);
        Assert.Equal(1, tU1);
        Assert.Equal(solB.Id, Assert.Single(soloU1).Id);

        var (soloU2, _) = await repo.BandejaAsync(inst, new AlcanceVisible(new HashSet<long> { u2 }), 1, 20);
        Assert.Equal(solC.Id, Assert.Single(soloU2).Id);

        var (vacio, totalVacio) = await repo.BandejaAsync(inst, AlcanceVisible.Vacio, 1, 20);
        Assert.Empty(vacio);
        Assert.Equal(0, totalVacio);

        var (pag, totalPag) = await repo.BandejaAsync(inst, AlcanceVisible.Total, 2, 1);
        Assert.Equal(2, totalPag);
        Assert.Equal(solC.Id, Assert.Single(pag).Id);
    }

    [Fact]
    public async Task ResolverAsync_sella_estado_resuelto_por_y_bitacora()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("act-res");
        var (_, persona) = await Sembrar(datos, inst, "res");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudActualizacionRepositorio(db);

        var s = Sol(inst, persona);
        await repo.CrearAsync(s, 1);
        s.Estado = EstadoSolicitudActualizacion.Rechazada;
        s.MotivoResolucion = "datos incompletos";
        await repo.ResolverAsync(s, "actualizacion_rechazada", 9);

        var r = (await repo.ObtenerAsync(inst, s.Id))!;
        Assert.Equal(EstadoSolicitudActualizacion.Rechazada, r.Estado);
        Assert.Equal(9, r.ResueltoPor);
        Assert.NotNull(r.FechaResolucion);
        Assert.Equal("datos incompletos", r.MotivoResolucion);
        Assert.False(await repo.HayPendienteAsync(inst, persona));

        await using var admin = datos.Admin();
        var acciones = await admin.Bitacora
            .Where(x => x.InstitucionId == inst && x.Entidad == "solicitudactualizaciondatos")
            .Select(x => x.Accion).ToListAsync();
        Assert.Contains("actualizacion_rechazada", acciones);
    }

    [Fact]
    public async Task ActualizarDatos_aplica_solo_los_campos_dados_y_registra_antes_y_despues()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("act-apl");
        var (_, persona) = await Sembrar(datos, inst, "apl");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new PersonaRepositorio(db);

        var cambios = new CambiosDatos(
            Nombre: "Beatriz", PrimerApellido: null, SegundoApellido: null, FechaNacimiento: null,
            TipoIdentificacion: null, NumeroIdentificacion: null,
            ContactosEmergencia: null,
            Beneficiarios: [new Beneficiario("Hijo", "1-111-111", "Hijo", 100m)]);
        await repo.ActualizarDatosAsync(inst, persona, cambios, 5);

        var p = (await repo.ObtenerAsync(inst, persona))!;
        Assert.Equal("Beatriz", p.Nombre);                         // cambiado
        Assert.Equal("Mora", p.PrimerApellido);                    // intacto (null = no cambia)
        Assert.Equal("Vega", p.SegundoApellido);                   // intacto
        Assert.Equal(new DateOnly(1990, 5, 20), p.FechaNacimiento); // intacto
        Assert.Equal(TipoIdentificacion.Cedula, p.TipoIdentificacion); // intacto
        Assert.Equal("act-apl", p.NumeroIdentificacion);           // intacto
        Assert.Contains("Hijo", p.BeneficiariosJson);              // reserializado al jsonb
        Assert.Equal("[]", p.ContactosEmergenciaJson);             // intacto (no se envio)

        await using var admin = datos.Admin();
        var bit = await admin.Bitacora.SingleAsync(x => x.InstitucionId == inst
            && x.Accion == "persona_datos_actualizados" && x.EntidadId == persona.ToString());
        Assert.Contains("Ana", bit.ValorAnterior!);     // nombre anterior en el snapshot
        Assert.Contains("Beatriz", bit.ValorNuevo!);    // nombre nuevo
        Assert.Contains("Hijo", bit.ValorNuevo!);       // beneficiarios nuevos
        Assert.Equal(5, bit.UsuarioId);
    }

    [Fact]
    public async Task ActualizarDatos_parsea_tipo_identificacion_y_deja_lo_demas_igual()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("act-tipo");
        var (_, persona) = await Sembrar(datos, inst, "tipo");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new PersonaRepositorio(db);

        var cambios = new CambiosDatos(null, null, null, null, "Dimex", "99-8888", null, null);
        await repo.ActualizarDatosAsync(inst, persona, cambios, 1);

        var p = (await repo.ObtenerAsync(inst, persona))!;
        Assert.Equal(TipoIdentificacion.Dimex, p.TipoIdentificacion);
        Assert.Equal("99-8888", p.NumeroIdentificacion);
        Assert.Equal("Ana", p.Nombre); // intacto
    }
}
