using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Asistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion.Asistencia;

public class MotivoAsistenciaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Sfx() => Guid.NewGuid().ToString("N")[..8];

    private static MotivoAsistencia Motivo(string nombre) =>
        new() { Nombre = nombre, AplicaA = "JustificacionTardia,JustificacionAusencia", Activo = true };

    [Fact]
    public async Task Crea_lista_y_actualiza_motivos_de_su_institucion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mot-a-" + Sfx());
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new MotivoAsistenciaRepositorio(db);
        var m = await repo.CrearAsync(inst, Motivo("Cita medica"));
        Assert.True(m.Id > 0);
        Assert.Contains(await repo.ListarAsync(inst), x => x.Nombre == "Cita medica");
        Assert.True(await repo.ActualizarAsync(inst, m.Id, "Cita CCSS", "JustificacionSalidaTemprana", false));
        var r = (await repo.ObtenerAsync(inst, m.Id))!;
        Assert.Equal("JustificacionSalidaTemprana", r.AplicaA);
        Assert.False(r.Activo);
        Assert.False(await repo.ActualizarAsync(inst, m.Id + 9999, "x", "JustificacionTardia", true));
    }

    [Fact]
    public async Task Rls_no_deja_ver_motivos_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("mot-ra-" + Sfx());
        var b = await d.Institucion("mot-rb-" + Sfx());
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            await new MotivoAsistenciaRepositorio(db).CrearAsync(a, Motivo("Solo A"));
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
        {
            Assert.Empty(await db.MotivosAsistencia.ToListAsync());
            Assert.Empty(await new MotivoAsistenciaRepositorio(db).ListarAsync(b));
        }
    }

    [Fact]
    public async Task Solicitud_persiste_y_recupera_MotivoId_y_nuevo_tipo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mot-s-" + Sfx());
        long personaId;
        await using (var adm = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "mo-" + Sfx(),
                Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            adm.Personas.Add(p);
            await adm.SaveChangesAsync();
            personaId = p.Id;
        }
        long motivoId, solId;
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            motivoId = (await new MotivoAsistenciaRepositorio(db).CrearAsync(inst, Motivo("Tramite"))).Id;
            var s = new SolicitudAsistencia
            {
                InstitucionId = inst, PersonaId = personaId, Fecha = new DateOnly(2026, 3, 2),
                Tipo = TipoSolicitudAsistencia.JustificacionTardia, Motivo = "x", SolicitadoPor = "u", MotivoId = motivoId,
            };
            db.SolicitudesAsistencia.Add(s);
            await db.SaveChangesAsync();
            solId = s.Id;
        }
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var s = await db.SolicitudesAsistencia.AsNoTracking().FirstAsync(x => x.Id == solId);
            Assert.Equal(motivoId, s.MotivoId);
            Assert.Equal(TipoSolicitudAsistencia.JustificacionTardia, s.Tipo);
        }
    }
}
