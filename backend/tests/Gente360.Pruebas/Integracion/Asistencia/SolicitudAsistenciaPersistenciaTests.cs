using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Asistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion.Asistencia;

public class SolicitudAsistenciaPersistenciaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static SolicitudAsistencia Nueva(long inst, long persona, DateOnly fecha, EstadoSolicitudAsistencia estado) => new()
    {
        InstitucionId = inst, PersonaId = persona, Fecha = fecha, Tipo = TipoSolicitudAsistencia.CorreccionMarca,
        HoraEntradaPropuesta = new TimeOnly(8, 0), HoraSalidaPropuesta = new TimeOnly(17, 0),
        Motivo = "Olvid\u00e9 marcar", Estado = estado, SolicitadoPor = "1",
    };

    [Fact]
    public async Task Solicitud_se_guarda_y_lee_por_persona_y_dia()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sol-asist-ok");
        var persona = await VacSiembra.Persona(d, inst, "sol-asist-ok", null, conPrograma: false);
        var dia = new DateOnly(2027, 3, 2);
        await using (var db = d.Admin())
        {
            db.SolicitudesAsistencia.Add(Nueva(inst, persona, dia, EstadoSolicitudAsistencia.Aprobada));
            db.SolicitudesAsistencia.Add(Nueva(inst, persona, dia, EstadoSolicitudAsistencia.Solicitada));
            db.SolicitudesAsistencia.Add(Nueva(inst, persona, dia.AddDays(1), EstadoSolicitudAsistencia.Aprobada));
            await db.SaveChangesAsync();
        }

        await using var app = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var aprobadas = await new SolicitudAsistenciaRepositorio(app).AprobadasDelDiaAsync(inst, persona, dia);
        var s = Assert.Single(aprobadas);
        Assert.Equal(new TimeOnly(8, 0), s.HoraEntradaPropuesta);
        Assert.Equal("Olvid\u00e9 marcar", s.Motivo);
        Assert.Equal(EstadoSolicitudAsistencia.Aprobada, s.Estado);
    }

    [Fact]
    public async Task Solicitud_respeta_RLS_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("sol-asist-rls-a");
        var b = await d.Institucion("sol-asist-rls-b");
        var persona = await VacSiembra.Persona(d, a, "sol-asist-rls-a", null, conPrograma: false);
        var dia = new DateOnly(2027, 3, 2);
        await using (var db = d.Admin())
        {
            db.SolicitudesAsistencia.Add(Nueva(a, persona, dia, EstadoSolicitudAsistencia.Aprobada));
            await db.SaveChangesAsync();
        }

        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            Assert.Single(await db.SolicitudesAsistencia.ToListAsync());
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
        {
            Assert.Empty(await db.SolicitudesAsistencia.ToListAsync());
            // Doble barrera: ni con la institucion ajena en el parametro aparece la fila.
            Assert.Empty(await new SolicitudAsistenciaRepositorio(db).AprobadasDelDiaAsync(a, persona, dia));
        }
    }
}
