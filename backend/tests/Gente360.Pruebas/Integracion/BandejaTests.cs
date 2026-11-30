using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Bandeja de verificacion: pendientes por poblacion, aislamiento y exclusion de resueltos.</summary>
public class BandejaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> Unidad(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string numero, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task Nombrar(DatosTenant d, long inst, long persona, long unidad)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
            UnidadId = unidad, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<long> Idioma(DatosTenant d, long inst, long persona, EstadoVerificacion estado, string nombre = "Ingl\u00e9s")
    {
        await using var db = d.Admin();
        var x = new Gente360.Dominio.Expediente.Atestados.Idioma
        {
            InstitucionId = inst, PersonaId = persona, Nombre = nombre, Nivel = NivelMcer.B2, EstadoVerificacion = estado,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Idiomas.Add(x);
        await db.SaveChangesAsync();
        return x.Id;
    }

    private static async Task<long> Capacitacion(DatosTenant d, long inst, long persona, EstadoVerificacion estado)
    {
        await using var db = d.Admin();
        var x = new Gente360.Dominio.Expediente.Atestados.Capacitacion
        {
            InstitucionId = inst, PersonaId = persona, Nombre = "Curso", Modalidad = ModalidadCapacitacion.Asistencia, Horas = 8,
            FechaInicio = new DateOnly(2024, 1, 1), EstadoVerificacion = estado, FechaCreacion = DateTimeOffset.UtcNow.AddMinutes(1),
        };
        db.Capacitaciones.Add(x);
        await db.SaveChangesAsync();
        return x.Id;
    }

    private static async Task<long> Sembrar(DatosTenant d, long inst, long persona, EstadoVerificacion estado, string tipo)
    {
        await using var db = d.Admin();
        Gente360.Dominio.Expediente.Atestados.Atestado x = tipo switch
        {
            "grado" => new GradoAcademico
            {
                NivelAcademicoId = await db.NivelesAcademicos.Select(n => n.Id).FirstAsync(),
                InstitucionEducativaId = await db.InstitucionesEducativas.Select(n => n.Id).FirstAsync(),
                Carrera = "C", Titulo = "T", FechaObtencion = new DateOnly(2015, 1, 1), NumeroTituloRegistro = "R",
            },
            "certificacion" => new Certificacion { Nombre = "Cert", EntidadEmisora = "E" },
            "capacitacion" => new Gente360.Dominio.Expediente.Atestados.Capacitacion
            {
                Nombre = "Curso", Modalidad = ModalidadCapacitacion.Asistencia, Horas = 8, FechaInicio = new DateOnly(2024, 1, 1),
            },
            "experiencia" => new ExperienciaLaboral
            {
                Empleador = "Emp", Puesto = "Pue", Tipo = TipoExperiencia.Profesional, FechaInicio = new DateOnly(2020, 1, 1),
            },
            _ => new Gente360.Dominio.Expediente.Atestados.Idioma { Nombre = "Idioma", Nivel = NivelMcer.B2 },
        };
        x.InstitucionId = inst; x.PersonaId = persona; x.EstadoVerificacion = estado; x.FechaCreacion = DateTimeOffset.UtcNow;
        db.Add(x);
        await db.SaveChangesAsync();
        return x.Id;
    }

    [Fact]
    public async Task Alcance_y_estado_se_filtran_en_los_cinco_tipos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ban-5t");
        var uA = await Unidad(d, inst, "A");
        var uB = await Unidad(d, inst, "B");
        var jefe = await Persona(d, inst, "1", uA);
        var enA = await Persona(d, inst, "2", uA);
        var enB = await Persona(d, inst, "3", uB);
        await Nombrar(d, inst, jefe, uA);
        var esperados = new List<(string Tipo, long Id)>();
        foreach (var tipo in new[] { "grado", "certificacion", "capacitacion", "experiencia", "idioma" })
        {
            esperados.Add((tipo, await Sembrar(d, inst, enA, EstadoVerificacion.Pendiente, tipo)));
            await Sembrar(d, inst, enB, EstadoVerificacion.Pendiente, tipo);
            await Sembrar(d, inst, enB, EstadoVerificacion.EnRevision, tipo);
            await Sembrar(d, inst, enA, EstadoVerificacion.Verificado, tipo);
            await Sembrar(d, inst, enA, EstadoVerificacion.Rechazado, tipo);
        }

        var c = d.Cliente(await d.UsuarioPoblacion(inst, "v@ban-5t.test", jefe, ("atestados", "verificar")), inst);
        var p = (await c.GetFromJsonAsync<Pagina>("/atestados/bandeja"))!;

        Assert.Equal(5, p.Total);
        Assert.Equal(esperados.OrderBy(e => e.Tipo).ThenBy(e => e.Id),
            p.Items.Select(i => (i.Tipo, i.Id)).OrderBy(e => e.Tipo).ThenBy(e => e.Id));
        Assert.All(p.Items, i => Assert.Equal(enA, i.PersonaId));
    }

    private record Item(string Tipo, long Id, long PersonaId, string PersonaNombre, string Titulo, string Estado);
    private record Pagina(List<Item> Items, int Total);

    [Fact]
    public async Task Verificador_acotado_ve_solo_pendientes_de_su_poblacion_y_no_los_resueltos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ban-alc");
        var uA = await Unidad(d, inst, "A");
        var uB = await Unidad(d, inst, "B");
        var jefe = await Persona(d, inst, "1", uA);
        var enA = await Persona(d, inst, "2", uA);
        var enB = await Persona(d, inst, "3", uB);
        await Nombrar(d, inst, jefe, uA);
        var idA = await Idioma(d, inst, enA, EstadoVerificacion.Pendiente);
        var capA = await Capacitacion(d, inst, enA, EstadoVerificacion.EnRevision);
        await Idioma(d, inst, enA, EstadoVerificacion.Verificado);
        await Idioma(d, inst, enA, EstadoVerificacion.Rechazado);
        await Idioma(d, inst, enA, EstadoVerificacion.RequiereSubsanacion);
        await Idioma(d, inst, enB, EstadoVerificacion.Pendiente);

        var c = d.Cliente(await d.UsuarioPoblacion(inst, "v@ban-alc.test", jefe, ("atestados", "verificar")), inst);
        var p = (await c.GetFromJsonAsync<Pagina>("/atestados/bandeja"))!;

        Assert.Equal(2, p.Total);
        Assert.Equal(new[] { idA, capA }.Order(), p.Items.Select(i => i.Id).Order());
        Assert.Equal("capacitacion", p.Items[0].Tipo); // la mas reciente primero
        Assert.Equal("EnRevision", p.Items[0].Estado);
        Assert.All(p.Items, i => Assert.Equal(enA, i.PersonaId));
        Assert.StartsWith("N2", p.Items[0].PersonaNombre);
    }

    [Fact]
    public async Task Con_ver_todas_ve_todo_lo_pendiente_y_pagina()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ban-todo");
        var uA = await Unidad(d, inst, "A");
        var uB = await Unidad(d, inst, "B");
        var p1 = await Persona(d, inst, "1", uA);
        var p2 = await Persona(d, inst, "2", uB);
        var p3 = await Persona(d, inst, "3", null);
        await Idioma(d, inst, p1, EstadoVerificacion.Pendiente);
        await Idioma(d, inst, p2, EstadoVerificacion.Pendiente);
        await Idioma(d, inst, p3, EstadoVerificacion.Pendiente);
        await Idioma(d, inst, p3, EstadoVerificacion.Verificado);
        var c = d.Cliente(await d.Usuario(inst, "t@ban-todo.test", permisos: [("atestados", "verificar"), ("personas", "ver.todas")]), inst);

        var todo = (await c.GetFromJsonAsync<Pagina>("/atestados/bandeja"))!;
        Assert.Equal(3, todo.Total);
        Assert.Equal(3, todo.Items.Count);

        var pag = (await c.GetFromJsonAsync<Pagina>("/atestados/bandeja?pagina=2&tamano=2"))!;
        Assert.Equal(3, pag.Total);
        Assert.Single(pag.Items);
    }

    [Fact]
    public async Task Aisla_instituciones_y_exige_permiso()
    {
        var d = new DatosTenant(pg);
        var instA = await d.Institucion("ban-ia");
        var instB = await d.Institucion("ban-ib");
        var pa = await Persona(d, instA, "1", null);
        var pb = await Persona(d, instB, "1", null);
        await Idioma(d, instA, pa, EstadoVerificacion.Pendiente);
        await Idioma(d, instB, pb, EstadoVerificacion.Pendiente);
        var cA = d.Cliente(await d.Usuario(instA, "t@ban-ia.test", permisos: [("atestados", "verificar"), ("personas", "ver.todas")]), instA);
        var sinPermiso = d.Cliente(await d.Usuario(instA, "s@ban-ia.test", permisos: [("personas", "ver.todas")]), instA);

        var p = (await cA.GetFromJsonAsync<Pagina>("/atestados/bandeja"))!;
        Assert.Equal(1, p.Total);
        Assert.Equal(pa, p.Items[0].PersonaId);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync("/atestados/bandeja")).StatusCode);
    }
}
