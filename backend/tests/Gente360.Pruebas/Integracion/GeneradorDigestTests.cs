using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Generador de digest diario: por cada aprobador/jefe con pendientes (vacaciones + permisos + acciones), UNA
/// notificacion pendiente_digest con el conteo, encolada a Correo. Guardado por cursor.FechaDigest (una vez al dia).
/// Rol de la app (RLS real) + reloj falso.
/// </summary>
public class GeneradorDigestTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 2);
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 6, 0, 0, TimeSpan.Zero);

    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private async Task<int> Generar(long inst)
    {
        await using var db = App(inst);
        var gen = new GeneradorDigest(db,
            new NotificacionRepositorio(db), new EntregaRepositorio(db), new CursorNotificacionRepositorio(db));
        return await gen.GenerarDigestAsync(inst, Hoy, Ahora);
    }

    private static async Task<IReadOnlyList<Notificacion>> Notificaciones(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync();
    }

    private static async Task<IReadOnlyList<EntregaNotificacion>> Entregas(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.EntregasNotificacion.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync();
    }

    private static async Task<DateOnly?> FechaDigest(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return (await db.CursoresNotificacion.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst))?.FechaDigest;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, long? unidadId = null)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula,
            NumeroIdentificacion = "ID-" + Guid.NewGuid().ToString("N")[..10],
            Nombre = "Nombre", PrimerApellido = "Apellido", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow, UnidadId = unidadId,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> CrearUnidad(DatosTenant d, long inst, long? padreId = null)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad
        {
            InstitucionId = inst, Codigo = "U-" + Guid.NewGuid().ToString("N")[..8], Nombre = "Unidad",
            PadreId = padreId, Activo = true,
        };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task DesignarAprobador(DatosTenant d, long inst, long unidadId, long personaId)
    {
        await using var db = d.Admin();
        db.AprobadoresVacaciones.Add(new AprobadorVacaciones { InstitucionId = inst, UnidadId = unidadId, PersonaId = personaId });
        await db.SaveChangesAsync();
    }

    private static async Task VacacionesSolicitada(DatosTenant d, long inst, long personaId)
    {
        await using var db = d.Admin();
        db.SolicitudesVacaciones.Add(new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = personaId, FechaDesde = new DateOnly(2026, 12, 20),
            FechaHasta = new DateOnly(2026, 12, 24), DiasHabiles = 5, Estado = EstadoSolicitud.Solicitada,
            SolicitadoPor = 0, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task PermisoSolicitada(DatosTenant d, long inst, long personaId)
    {
        await using var db = d.Admin();
        var t = new TipoPermiso { InstitucionId = inst, Nombre = "Personal", Codigo = "P-" + Guid.NewGuid().ToString("N")[..8], UnidadMedida = UnidadMedidaPermiso.Dias, Activo = true };
        db.TiposPermiso.Add(t);
        await db.SaveChangesAsync();
        db.SolicitudesPermiso.Add(new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = personaId, TipoPermisoId = t.Id, Cantidad = 1,
            FechaDesde = new DateOnly(2026, 12, 15), FechaHasta = new DateOnly(2026, 12, 15),
            Estado = EstadoSolicitudPermiso.Solicitada, SolicitadoPor = 0, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task AccionEnAprobacion(DatosTenant d, long inst, long personaId, long aprobadorPersonaId)
    {
        await using var db = d.Admin();
        var ta = new TipoAprobacion { InstitucionId = inst, Nombre = "TA", Activo = true };
        db.TiposAprobacion.Add(ta);
        await db.SaveChangesAsync();
        var tap = new TipoAccionPersonal
        {
            InstitucionId = inst, Nombre = "Traslado", Codigo = "C-" + Guid.NewGuid().ToString("N")[..8],
            Clase = ClaseMovimiento.Traslado, TipoAprobacionId = ta.Id, Activo = true,
        };
        db.TiposAccionPersonal.Add(tap);
        await db.SaveChangesAsync();
        var s = new SolicitudAccionPersonal
        {
            InstitucionId = inst, PersonaId = personaId, TipoAccionPersonalId = tap.Id, Puesto = "P",
            Clase = "Clase", Jornada = "Tiempo completo", Condicion = Condicion.Propiedad,
            FechaEfectiva = new DateOnly(2026, 2, 1), Estado = EstadoSolicitudAccion.EnAprobacion,
            NivelActual = 1, SolicitadoPor = 0, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesAccionPersonal.Add(s);
        await db.SaveChangesAsync();
        db.AprobacionesAccion.Add(new AprobacionAccion
        {
            InstitucionId = inst, SolicitudId = s.Id, Orden = 1,
            AprobadorPersonaId = aprobadorPersonaId, Estado = EstadoPasoAprobacion.Pendiente,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Aprobador_con_tres_pendientes_recibe_un_digest_con_el_conteo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("di-tres");
        var unidad = await CrearUnidad(d, inst);
        var aprobador = await Persona(d, inst);
        var uAprob = await d.UsuarioPoblacion(inst, "aprob@di-tres.test", aprobador);
        await DesignarAprobador(d, inst, unidad, aprobador);
        var solicitante = await Persona(d, inst, unidad);
        await VacacionesSolicitada(d, inst, solicitante);
        await PermisoSolicitada(d, inst, solicitante);
        await AccionEnAprobacion(d, inst, solicitante, aprobador);

        var creadas = await Generar(inst);

        Assert.Equal(1, creadas);
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal("pendiente_digest", n.Tipo);
        Assert.Equal(uAprob, n.UsuarioId);
        Assert.Contains("3", n.Cuerpo);
        Assert.EndsWith(":" + Hoy.ToString("yyyy-MM-dd"), n.ClaveDedup);
        var e = Assert.Single(await Entregas(d, inst));
        Assert.Equal(CanalEntrega.Correo, e.Canal);
    }

    [Fact]
    public async Task Sin_pendientes_no_genera_digest()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("di-nada");
        var unidad = await CrearUnidad(d, inst);
        var aprobador = await Persona(d, inst);
        await d.UsuarioPoblacion(inst, "aprob@di-nada.test", aprobador);
        await DesignarAprobador(d, inst, unidad, aprobador);

        Assert.Equal(0, await Generar(inst));
        Assert.Empty(await Notificaciones(d, inst));
    }

    [Fact]
    public async Task FechaDigest_evita_repetir_el_mismo_dia()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("di-idem");
        var unidad = await CrearUnidad(d, inst);
        var aprobador = await Persona(d, inst);
        await d.UsuarioPoblacion(inst, "aprob@di-idem.test", aprobador);
        await DesignarAprobador(d, inst, unidad, aprobador);
        var solicitante = await Persona(d, inst, unidad);
        await VacacionesSolicitada(d, inst, solicitante);

        Assert.Equal(1, await Generar(inst));
        Assert.Equal(Hoy, await FechaDigest(d, inst));
        Assert.Equal(0, await Generar(inst)); // mismo dia: no repite
        Assert.Single(await Notificaciones(d, inst));
    }

    [Fact]
    public async Task Pendiente_de_accion_por_nivel_cuenta_para_el_aprobador()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("di-accion");
        var aprobador = await Persona(d, inst);
        var uAprob = await d.UsuarioPoblacion(inst, "aprob@di-accion.test", aprobador);
        var solicitante = await Persona(d, inst);
        await AccionEnAprobacion(d, inst, solicitante, aprobador);

        Assert.Equal(1, await Generar(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal(uAprob, n.UsuarioId);
        Assert.Contains("1", n.Cuerpo);
    }
}
