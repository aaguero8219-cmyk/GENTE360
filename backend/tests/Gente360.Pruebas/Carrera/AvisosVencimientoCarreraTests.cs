using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Equipo;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Plazas;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 8: avisos de vencimiento de reconocimientos de carrera (180/90/30) y supresion del aviso generico.</summary>
public class AvisosVencimientoCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Base(DatosTenant D, long Inst, long PersonaId, long ReglaId, long UsuarioId);

    private async Task<Base> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "3-3333-" + codigo,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        var r = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2020, 1, 1) };
        db.Personas.Add(p);
        db.ReglasCarrera.Add(r);
        await db.SaveChangesAsync();
        var u = await d.UsuarioPoblacion(inst, $"t@{codigo}.test", p.Id);
        return new Base(d, inst, p.Id, r.Id, u);
    }

    private static ReconocimientoCarrera Rec(Base b, string tipo, long atestadoId, DateOnly ultimoDia) => new()
    {
        InstitucionId = b.Inst, PersonaId = b.PersonaId, AtestadoTipo = tipo, AtestadoId = atestadoId,
        Origen = OrigenReconocimiento.Local, Puntos = 6m, Rige = new(2024, 3, 1), UltimoDiaPago = ultimoDia,
        ReglaAplicadaId = b.ReglaId, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
    };

    private static async Task<int> Generar(Base b, DateOnly hoy)
    {
        await using var db = b.D.Admin();
        return await new GeneradorVencimientosCarrera(db, new NotificacionRepositorio(db), new EntregaRepositorio(db), new ResolutorDestinatarios(db))
            .GenerarAsync(b.Inst, hoy);
    }

    private static async Task<List<Notificacion>> Notis(Base b, string tipo)
    {
        await using var db = b.D.Admin();
        return await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == b.Inst && x.Tipo == tipo).ToListAsync();
    }

    [Fact]
    public async Task Aviso_un_solo_mensaje_por_umbral()
    {
        var b = await Preparar("avc-umbral");
        await using (var db = b.D.Admin())
        {
            db.Reconocimientos.Add(Rec(b, "GradoAcademico", 1, new DateOnly(2027, 6, 30)));
            await db.SaveChangesAsync();
        }
        // Faltan 170 dias -> banda 180. Re-correr el mismo dia no duplica.
        var hoy = new DateOnly(2027, 6, 30).AddDays(-170);
        Assert.Equal(1, await Generar(b, hoy));
        Assert.Equal(0, await Generar(b, hoy));
        Assert.Equal(0, await Generar(b, hoy.AddDays(5))); // misma banda (165 dias)

        // Entrar a la banda 90 y a la 30 avisa de nuevo, una vez cada una.
        Assert.Equal(1, await Generar(b, new DateOnly(2027, 6, 30).AddDays(-90)));
        Assert.Equal(1, await Generar(b, new DateOnly(2027, 6, 30).AddDays(-30)));
        Assert.Equal(0, await Generar(b, new DateOnly(2027, 6, 30).AddDays(-30)));

        var notis = await Notis(b, "venc_carrera");
        Assert.Equal(3, notis.Count);
        Assert.All(notis, n => Assert.Equal(b.UsuarioId, n.UsuarioId));
        Assert.Equal(new[] { 180, 30, 90 }.OrderBy(x => x), notis.Select(n => int.Parse(n.ClaveDedup.Split(':')[2])).OrderBy(x => x));
        Assert.All(notis, n => Assert.StartsWith("venc-carrera:", n.ClaveDedup));
        Assert.All(notis, n => Assert.EndsWith($":{b.UsuarioId}", n.ClaveDedup));

        // Fuera de la ventana (> 180 dias) o ya vencido: no avisa.
        Assert.Equal(0, await Generar(b, new DateOnly(2027, 6, 30).AddDays(-400)));
        Assert.Equal(0, await Generar(b, new DateOnly(2027, 7, 1)));
    }

    [Fact]
    public async Task Aviso_muestra_atestado_puntos_fecha_y_monto_mensual()
    {
        var b = await Preparar("avc-contenido");
        long gradoId;
        await using (var db = b.D.Admin())
        {
            var g = new Capacitacion { InstitucionId = b.Inst, PersonaId = b.PersonaId, Nombre = "Licenciatura en Derecho", Modalidad = ModalidadCapacitacion.Participacion, Horas = 8, FechaInicio = new(2026, 1, 1), EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow };
            db.Capacitaciones.Add(g);
            await db.SaveChangesAsync();
            gradoId = g.Id;
            db.Reconocimientos.Add(Rec(b, "Capacitacion", gradoId, new DateOnly(2027, 1, 31)));
            await db.SaveChangesAsync();
            await db.SaveChangesAsync();
        }
        Assert.Equal(1, await Generar(b, new DateOnly(2027, 1, 31).AddDays(-30)));

        var n = Assert.Single(await Notis(b, "venc_carrera"));
        Assert.Contains("Licenciatura en Derecho", n.Cuerpo);
        Assert.Contains("6", n.Cuerpo);
        Assert.Contains("31/01/2027", n.Cuerpo);
        Assert.Contains((6m * 1500m).ToString("N2", System.Globalization.CultureInfo.InvariantCulture), n.Cuerpo);
        Assert.Equal("carrera", n.EntidadTipo);
    }

    [Fact]
    public async Task Aviso_capacitacion_con_puntos_se_sustituye_por_el_de_carrera()
    {
        var b = await Preparar("avc-sustituye");
        var hoy = new DateOnly(2027, 1, 1);
        var vence = hoy.AddDays(20);
        await using (var db = b.D.Admin())
        {
            // Curso A: gana puntos de carrera. Curso B: no.
            var a = new Capacitacion { InstitucionId = b.Inst, PersonaId = b.PersonaId, Nombre = "Curso A", Modalidad = ModalidadCapacitacion.Participacion, Horas = 8, FechaInicio = new(2026, 1, 1), FechaVencimiento = vence, EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow };
            var c = new Capacitacion { InstitucionId = b.Inst, PersonaId = b.PersonaId, Nombre = "Curso B", Modalidad = ModalidadCapacitacion.Participacion, Horas = 8, FechaInicio = new(2026, 1, 1), FechaVencimiento = vence, EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow };
            db.Capacitaciones.AddRange(a, c);
            await db.SaveChangesAsync();
            db.Reconocimientos.Add(Rec(b, "Capacitacion", a.Id, vence));
            await db.SaveChangesAsync();
        }

        await using (var db = b.D.Admin())
        {
            var gen = new GeneradorVencimientos(db, new EquipoConsulta(db, new PlazaRepositorio(db)),
                new NotificacionRepositorio(db), new EntregaRepositorio(db), new ResolutorDestinatarios(db));
            await gen.GenerarVencimientosAsync(b.Inst, hoy);
        }
        await Generar(b, hoy);

        var genericas = await Notis(b, "venc_capacitacion");
        var carrera = await Notis(b, "venc_carrera");
        Assert.Single(genericas); // solo el curso sin puntos
        Assert.Single(carrera);   // solo el curso con puntos
        Assert.Single(carrera, n => n.Cuerpo.Contains("Curso A"));
    }
}
