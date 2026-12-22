using System.Reflection;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Reportes;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Reportes;
using Gente360.Infraestructura.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Historico consolidado por persona (Inc 24): nombramientos, incapacidades, cursos y vacaciones.</summary>
public class ExpedienteHistoricoConsultaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Corte = new(2026, 6, 30);

    private ExpedienteHistoricoConsulta Servicio(long inst)
    {
        var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var saldo = new SaldoVacacionesServicio(new PersonaRepositorio(db), new PeriodoNoComputableRepositorio(db),
            new ProgramaVacacionesRepositorio(db), new PeriodoVacacionesRepositorio(db));
        return new ExpedienteHistoricoConsulta(db, saldo);
    }

    private async Task<(long Inst, long Persona)> Sembrar(string codigo, bool conDatos)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var prog = new ProgramaVacaciones { InstitucionId = inst, Nombre = "Programa " + codigo };
        prog.Tramos.Add(new TramoVacaciones { InstitucionId = inst, DesdeMeses = 0, DiasHabilesPorAnio = 10 });
        db.ProgramasVacaciones.Add(prog);
        await db.SaveChangesAsync();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = codigo + "-1",
            Nombre = "Ana", PrimerApellido = "Mora", SegundoApellido = "Rojas", Estado = EstadoPersona.Activo,
            ProgramaVacacionesId = conDatos ? prog.Id : null,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        if (!conDatos) return (inst, p.Id);

        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = p.Id, Puesto = "Asistente", Clase = "A1", Jornada = "Tiempo completo",
            Condicion = Condicion.Interino, VigenciaDesde = new DateOnly(2020, 1, 1), VigenciaHasta = new DateOnly(2022, 3, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        });
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = p.Id, Puesto = "Profesional", Clase = "P1", Jornada = "Tiempo completo",
            Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2022, 3, 1), VigenciaHasta = null,
            FechaCreacion = DateTimeOffset.UtcNow,
        });
        var tipo = new TipoIncapacidad { InstitucionId = inst, Nombre = "Enfermedad", Codigo = "ENF", Emisora = EmisoraIncapacidad.CCSS };
        db.TiposIncapacidad.Add(tipo);
        await db.SaveChangesAsync();
        db.Incapacidades.Add(new Incapacidad
        {
            InstitucionId = inst, PersonaId = p.Id, TipoIncapacidadId = tipo.Id, Boleta = "B-77",
            FechaInicio = new DateOnly(2025, 2, 3), FechaFin = new DateOnly(2025, 2, 7), Dias = 5,
            Diagnostico = "SECRETO", Estado = EstadoIncapacidad.Registrada, FechaCreacion = DateTimeOffset.UtcNow,
        });
        db.GradosAcademicos.Add(new GradoAcademico
        {
            InstitucionId = inst, PersonaId = p.Id,
            NivelAcademicoId = await db.NivelesAcademicos.Select(n => n.Id).FirstAsync(),
            InstitucionEducativaId = await db.InstitucionesEducativas.Select(n => n.Id).FirstAsync(),
            Carrera = "Administracion", Titulo = "Licenciatura", FechaObtencion = new DateOnly(2019, 1, 1),
            FechaReconocimiento = new DateOnly(2021, 5, 10), NumeroTituloRegistro = "R-1",
            EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow,
        });
        db.Capacitaciones.Add(new Capacitacion
        {
            InstitucionId = inst, PersonaId = p.Id, Nombre = "Curso de ley", Modalidad = ModalidadCapacitacion.Aprovechamiento,
            Horas = 40, FechaInicio = new DateOnly(2023, 1, 1), FechaReconocimiento = new DateOnly(2023, 4, 2),
            FechaVencimiento = new DateOnly(2027, 4, 2), EstadoVerificacion = EstadoVerificacion.Pendiente,
            FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return (inst, p.Id);
    }

    [Fact]
    public async Task Consolida_las_cuatro_secciones_de_la_persona()
    {
        var (inst, persona) = await Sembrar("hist-a", true);
        var h = await Servicio(inst).ObtenerAsync(inst, persona, Corte);

        Assert.Equal("hist-a-1", h.Identificacion);
        Assert.Equal("Ana Mora Rojas", h.NombreCompleto);
        Assert.Equal(Corte, h.Corte);

        Assert.Equal(2, h.Nombramientos.Count);
        var cerrado = h.Nombramientos[0];
        var abierto = h.Nombramientos[1];
        Assert.NotNull(cerrado.VigenciaHasta);
        Assert.Equal(2, cerrado.Anios); Assert.Equal(2, cerrado.Meses);
        Assert.Null(abierto.VigenciaHasta);
        Assert.Equal(4, abierto.Anios); Assert.Equal(3, abierto.Meses); // 2022-03-01 a 2026-06-30
        Assert.True(h.DuracionTotal.Anios >= 6);

        var inc = Assert.Single(h.Incapacidades);
        Assert.Equal("Enfermedad", inc.Tipo); Assert.Equal("CCSS", inc.Emisora); Assert.Equal(5, inc.Dias); Assert.Equal("B-77", inc.Boleta);
        Assert.DoesNotContain(typeof(IncapacidadHistorica).GetProperties(BindingFlags.Public | BindingFlags.Instance),
            x => x.Name.Contains("Diagnostico", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(2, h.Cursos.Count);
        var grado = Assert.Single(h.Cursos, c => c.TipoAtestado == "Grado");
        Assert.Equal(2021, grado.AnioReconocimiento);
        var cap = Assert.Single(h.Cursos, c => c.TipoAtestado == "Capacitacion");
        Assert.Equal(2023, cap.AnioReconocimiento);
        Assert.Equal(new DateOnly(2027, 4, 2), cap.FechaVencimiento);

        Assert.True(h.TienePrograma);
        Assert.NotEmpty(h.Vacaciones);
    }

    [Fact]
    public async Task Persona_de_otra_institucion_no_se_filtra()
    {
        var (instA, _) = await Sembrar("hist-b1", true);
        var (_, personaB) = await Sembrar("hist-b2", true);
        var h = await Servicio(instA).ObtenerAsync(instA, personaB, Corte);
        Assert.Equal("", h.Identificacion);
        Assert.Empty(h.Nombramientos); Assert.Empty(h.Incapacidades); Assert.Empty(h.Cursos); Assert.Empty(h.Vacaciones);
    }

    [Fact]
    public async Task Persona_sin_datos_devuelve_listas_vacias()
    {
        var (inst, persona) = await Sembrar("hist-c", false);
        var h = await Servicio(inst).ObtenerAsync(inst, persona, Corte);
        Assert.Equal("hist-c-1", h.Identificacion);
        Assert.Empty(h.Nombramientos); Assert.Empty(h.Incapacidades); Assert.Empty(h.Cursos); Assert.Empty(h.Vacaciones);
        Assert.False(h.TienePrograma);
        Assert.Equal(0, h.DuracionTotal.Anios);
    }
}
