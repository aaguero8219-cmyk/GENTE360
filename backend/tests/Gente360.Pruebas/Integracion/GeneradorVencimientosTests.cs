using Gente360.Dominio.Equipo;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Equipo;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Plazas;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Generador de vencimientos: nombramientos plazo fijo, incapacidades y certificaciones que entran en una banda de
/// umbral (30/15/7). Idempotente por banda (clave venc:tipo:entidad:umbral): re-correr el mismo dia NO re-avisa.
/// Ruteo por tipo (jefatura / RH / persona). Rol de la app (RLS real) + reloj falso (hoy explicito).
/// </summary>
public class GeneradorVencimientosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 2);

    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private async Task<int> Generar(long inst)
    {
        await using var db = App(inst);
        var equipo = new EquipoConsulta(db, new PlazaRepositorio(db));
        var gen = new GeneradorVencimientos(db, equipo,
            new NotificacionRepositorio(db), new EntregaRepositorio(db), new ResolutorDestinatarios(db));
        return await gen.GenerarVencimientosAsync(inst, Hoy);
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

    private static async Task<long> CrearUnidad(DatosTenant d, long inst, long jefaturaPersonaId)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad
        {
            InstitucionId = inst, Codigo = "U-" + Guid.NewGuid().ToString("N")[..8], Nombre = "Unidad",
            JefaturaPersonaId = jefaturaPersonaId, Activo = true,
        };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task NombramientoPlazoFijo(DatosTenant d, long inst, long personaId, long unidadId, DateOnly hasta)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = personaId, UnidadId = unidadId, Puesto = "Profesional",
            Clase = "C", Jornada = "Tiempo completo", Condicion = Condicion.PlazoFijo,
            VigenciaDesde = new DateOnly(2026, 1, 1), VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task Incapacidad(DatosTenant d, long inst, long personaId, DateOnly fin)
    {
        await using var db = d.Admin();
        var t = new TipoIncapacidad
        {
            InstitucionId = inst, Nombre = "CCSS", Codigo = "T-" + Guid.NewGuid().ToString("N")[..8],
            Emisora = EmisoraIncapacidad.CCSS, CuentaAntiguedad = true, Activo = true,
        };
        db.TiposIncapacidad.Add(t);
        await db.SaveChangesAsync();
        db.Incapacidades.Add(new Incapacidad
        {
            InstitucionId = inst, PersonaId = personaId, TipoIncapacidadId = t.Id, Boleta = "B1",
            FechaInicio = new DateOnly(2026, 11, 1), FechaFin = fin, Dias = 10,
            Estado = EstadoIncapacidad.Registrada, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<long> Certificacion(DatosTenant d, long inst, long personaId, DateOnly? vence)
    {
        await using var db = d.Admin();
        var c = new Certificacion
        {
            InstitucionId = inst, PersonaId = personaId, Nombre = "Cert", EntidadEmisora = "X",
            FechaVencimiento = vence, EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Certificaciones.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    [Fact]
    public async Task Nombramiento_plazo_fijo_a_15_dias_avisa_a_jefatura_y_RH_umbral_15()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ve-nomb");
        var jefeP = await Persona(d, inst);
        var unidad = await CrearUnidad(d, inst, jefeP);
        var titular = await Persona(d, inst, unidad);
        var uJefe = await d.UsuarioPoblacion(inst, "jefe@ve-nomb.test", jefeP);
        var uRh = await d.UsuarioPoblacion(inst, "rh@ve-nomb.test", await Persona(d, inst), ("personas", "ver.todas"));
        await NombramientoPlazoFijo(d, inst, titular, unidad, Hoy.AddDays(15));

        var creadas = await Generar(inst);

        var notis = await Notificaciones(d, inst);
        Assert.Equal(2, creadas);
        Assert.All(notis, n => Assert.Equal("venc_nombramiento_plazo_fijo", n.Tipo));
        Assert.All(notis, n => Assert.Equal(SeveridadNotificacion.Aviso, n.Severidad));
        Assert.All(notis, n => Assert.Contains(":15:", n.ClaveDedup)); // banda umbral 15 en la clave (clave por usuario)
        Assert.Contains(notis, n => n.UsuarioId == uJefe);
        Assert.Contains(notis, n => n.UsuarioId == uRh);
    }

    [Fact]
    public async Task Segunda_corrida_el_mismo_dia_no_reavisa_la_misma_banda()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ve-idem");
        var jefeP = await Persona(d, inst);
        var unidad = await CrearUnidad(d, inst, jefeP);
        var titular = await Persona(d, inst, unidad);
        await d.UsuarioPoblacion(inst, "jefe@ve-idem.test", jefeP);
        await NombramientoPlazoFijo(d, inst, titular, unidad, Hoy.AddDays(15));

        Assert.Equal(1, await Generar(inst));
        Assert.Equal(0, await Generar(inst));
        Assert.Single(await Notificaciones(d, inst));
    }

    [Fact]
    public async Task Incapacidad_a_7_dias_avisa_venc_incapacidad()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ve-inc");
        var jefeP = await Persona(d, inst);
        var unidad = await CrearUnidad(d, inst, jefeP);
        var titular = await Persona(d, inst, unidad);
        var uJefe = await d.UsuarioPoblacion(inst, "jefe@ve-inc.test", jefeP);
        await Incapacidad(d, inst, titular, Hoy.AddDays(7));

        Assert.Equal(1, await Generar(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal("venc_incapacidad", n.Tipo);
        Assert.Equal(uJefe, n.UsuarioId);
        Assert.Contains(":7:", n.ClaveDedup);
    }

    [Fact]
    public async Task Certificacion_proxima_avisa_a_la_persona_y_RH()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ve-cert");
        var titular = await Persona(d, inst);
        var uTitular = await d.UsuarioPoblacion(inst, "titular@ve-cert.test", titular);
        var uRh = await d.UsuarioPoblacion(inst, "rh@ve-cert.test", await Persona(d, inst), ("personas", "ver.todas"));
        await Certificacion(d, inst, titular, Hoy.AddDays(10));

        Assert.Equal(2, await Generar(inst));
        var notis = await Notificaciones(d, inst);
        Assert.All(notis, n => Assert.Equal("venc_certificacion", n.Tipo));
        Assert.All(notis, n => Assert.Contains(":15:", n.ClaveDedup));
        Assert.Contains(notis, n => n.UsuarioId == uTitular);
        Assert.Contains(notis, n => n.UsuarioId == uRh);
    }

    [Fact]
    public async Task Fuera_de_los_30_dias_no_avisa()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ve-lejos");
        var jefeP = await Persona(d, inst);
        var unidad = await CrearUnidad(d, inst, jefeP);
        var titular = await Persona(d, inst, unidad);
        await d.UsuarioPoblacion(inst, "jefe@ve-lejos.test", jefeP);
        await NombramientoPlazoFijo(d, inst, titular, unidad, Hoy.AddDays(45));

        Assert.Equal(0, await Generar(inst));
        Assert.Empty(await Notificaciones(d, inst));
    }

    [Fact]
    public async Task Nombramiento_encola_correo_y_push_solo_al_crear()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ve-cola");
        var jefeP = await Persona(d, inst);
        var unidad = await CrearUnidad(d, inst, jefeP);
        var titular = await Persona(d, inst, unidad);
        await d.UsuarioPoblacion(inst, "jefe@ve-cola.test", jefeP);
        await NombramientoPlazoFijo(d, inst, titular, unidad, Hoy.AddDays(15));

        await Generar(inst);
        await Generar(inst); // segunda corrida: no debe duplicar entregas

        var entregas = await Entregas(d, inst);
        Assert.Equal(2, entregas.Count); // Correo + Push, una sola vez
        Assert.Contains(entregas, e => e.Canal == CanalEntrega.Correo);
        Assert.Contains(entregas, e => e.Canal == CanalEntrega.Push);
    }
}
