using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Permisos;
using Gente360.Infraestructura.Reportes;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Agregados de reportes (dotacion, permisos, incapacidades, atestados) con el rol de la app (RLS real) y 2 instituciones.</summary>
public class ReportesAgregadosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Corte = new(2026, 6, 30);

    private sealed record Sembrado(long Inst, long PActiva1, long PActiva2, long PPasiva, long PPre, long UnidadId);

    private static Persona NuevaPersona(long inst, string id, EstadoPersona estado, long? unidad, string nombre = "Ana") => new()
    {
        InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = id,
        Nombre = nombre, PrimerApellido = "Mora", SegundoApellido = "Rojas", Estado = estado, UnidadId = unidad,
        FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
    };

    private async Task<Sembrado> Sembrar(DatosTenant d, string codigo, int escala)
    {
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + codigo, Nombre = "Unidad " + codigo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        // escala multiplica los conteos de B para distinguirlos de A
        var a1 = NuevaPersona(inst, codigo + "-1", EstadoPersona.Activo, u.Id);
        var a2 = NuevaPersona(inst, codigo + "-2", EstadoPersona.Activo, null, "Beto");
        var pas = NuevaPersona(inst, codigo + "-3", EstadoPersona.Pasivo, u.Id);
        var pre = NuevaPersona(inst, codigo + "-4", EstadoPersona.Preingreso, null);
        db.Personas.AddRange(a1, a2, pas, pre);
        await db.SaveChangesAsync();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = a1.Id, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
            VigenciaDesde = new DateOnly(2020, 1, 1), VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
        });
        // Nombramiento cerrado antes del corte: no cuenta
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = a2.Id, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Interino,
            VigenciaDesde = new DateOnly(2020, 1, 1), VigenciaHasta = new DateOnly(2021, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        // Permisos
        var tDias = new TipoPermiso { InstitucionId = inst, Nombre = "Dias " + codigo, Codigo = "D", UnidadMedida = UnidadMedidaPermiso.Dias, ConGoce = true };
        var tHoras = new TipoPermiso { InstitucionId = inst, Nombre = "Horas " + codigo, Codigo = "H", UnidadMedida = UnidadMedidaPermiso.Horas, ConGoce = true };
        db.TiposPermiso.AddRange(tDias, tHoras);
        await db.SaveChangesAsync();
        SolicitudPermiso Sp(long tipo, EstadoSolicitudPermiso est, DateOnly desde, decimal cant) => new()
        {
            InstitucionId = inst, PersonaId = a1.Id, TipoPermisoId = tipo, FechaDesde = desde, FechaHasta = desde.AddDays(1),
            Cantidad = cant, Estado = est, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesPermiso.AddRange(
            Sp(tDias.Id, EstadoSolicitudPermiso.Aprobada, new DateOnly(2026, 3, 2), 2 * escala),
            Sp(tDias.Id, EstadoSolicitudPermiso.Aprobada, new DateOnly(2026, 4, 6), 3),
            Sp(tDias.Id, EstadoSolicitudPermiso.Rechazada, new DateOnly(2026, 5, 4), 5),
            Sp(tDias.Id, EstadoSolicitudPermiso.Cancelada, new DateOnly(2026, 5, 11), 5),
            Sp(tDias.Id, EstadoSolicitudPermiso.Aprobada, new DateOnly(2025, 3, 3), 7));
        db.SolicitudesPermiso.Add(new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = a1.Id, TipoPermisoId = tHoras.Id, Fecha = new DateOnly(2026, 2, 3),
            HoraInicio = new TimeOnly(8, 0), HoraFin = new TimeOnly(10, 30), Cantidad = 2.5m * escala,
            Estado = EstadoSolicitudPermiso.Aprobada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        // Incapacidades
        var tInc = new TipoIncapacidad { InstitucionId = inst, Nombre = "Enf " + codigo, Codigo = "ENF", Emisora = EmisoraIncapacidad.CCSS };
        db.TiposIncapacidad.Add(tInc);
        await db.SaveChangesAsync();
        Incapacidad Inc(DateOnly ini, int dias, EstadoIncapacidad est) => new()
        {
            InstitucionId = inst, PersonaId = a1.Id, TipoIncapacidadId = tInc.Id, Boleta = "B", FechaInicio = ini, FechaFin = ini.AddDays(dias - 1),
            Dias = dias, Estado = est, CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Incapacidades.AddRange(
            Inc(new DateOnly(2026, 2, 2), 3 * escala, EstadoIncapacidad.Registrada),
            Inc(new DateOnly(2026, 5, 4), 4, EstadoIncapacidad.Registrada),
            Inc(new DateOnly(2026, 6, 1), 9, EstadoIncapacidad.Anulada),
            Inc(new DateOnly(2025, 6, 1), 9, EstadoIncapacidad.Registrada));
        await db.SaveChangesAsync();

        // Atestados: 5 tipos
        var nivel = new NivelAcademico { Nombre = "Nivel " + Guid.NewGuid().ToString("N"), Orden = 1 };
        var edu = new InstitucionEducativa { Nombre = "Edu " + Guid.NewGuid().ToString("N") };
        db.NivelesAcademicos.Add(nivel);
        db.InstitucionesEducativas.Add(edu);
        await db.SaveChangesAsync();
        var ahora = DateTimeOffset.UtcNow;
        db.GradosAcademicos.Add(new GradoAcademico { InstitucionId = inst, PersonaId = a1.Id, NivelAcademicoId = nivel.Id, InstitucionEducativaId = edu.Id, Carrera = "X", Titulo = "T", NumeroTituloRegistro = "1", FechaObtencion = new DateOnly(2010, 1, 1), FechaCreacion = ahora }); // Pendiente
        db.Certificaciones.Add(new Certificacion { InstitucionId = inst, PersonaId = a1.Id, Nombre = "C", EntidadEmisora = "E", EstadoVerificacion = EstadoVerificacion.EnRevision, FechaCreacion = ahora });
        db.Capacitaciones.Add(new Capacitacion { InstitucionId = inst, PersonaId = a2.Id, Nombre = "K", Horas = 10, FechaInicio = new DateOnly(2024, 1, 1), EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = ahora });
        db.ExperienciasLaborales.Add(new ExperienciaLaboral { InstitucionId = inst, PersonaId = a2.Id, Empleador = "Emp", Puesto = "P", FechaInicio = new DateOnly(2015, 1, 1), EstadoVerificacion = EstadoVerificacion.Rechazado, FechaCreacion = ahora });
        db.Idiomas.Add(new Idioma { InstitucionId = inst, PersonaId = a2.Id, Nombre = "Ingles", Nivel = NivelMcer.B2, FechaCreacion = ahora }); // Pendiente
        await db.SaveChangesAsync();

        return new Sembrado(inst, a1.Id, a2.Id, pas.Id, pre.Id, u.Id);
    }

    private ReportesConsulta Servicio(long inst) => new(pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }));

    private async Task<(Sembrado A, Sembrado B)> DosInstituciones(string tag)
    {
        var d = new DatosTenant(pg);
        var a = await Sembrar(d, "rep-a-" + tag, 1);
        var b = await Sembrar(d, "rep-b-" + tag, 10);
        return (a, b);
    }

    [Fact]
    public async Task Migracion_siembra_el_permiso_reportes_ver()
    {
        await using var db = new DatosTenant(pg).Admin();
        Assert.Equal(1, await db.Permisos.CountAsync(p => p.Recurso == "reportes" && p.Accion == "ver"));
    }

    [Fact]
    public async Task Dotacion_cuenta_por_estado_unidad_y_condicion()
    {
        var (a, _) = await DosInstituciones("dot");
        var r = await Servicio(a.Inst).DotacionAsync(a.Inst, Corte);
        Assert.Equal(2, r.TotalActivos);
        Assert.Equal(1, r.TotalPasivos);
        Assert.Equal(1, r.TotalPreingreso);
        Assert.Equal(4, r.PorEstado.Sum(x => x.Cantidad));
        Assert.Contains(r.PorUnidad, x => x.UnidadId == a.UnidadId && x.Cantidad == 1 && x.Unidad == "Unidad rep-a-dot");
        Assert.Contains(r.PorUnidad, x => x.UnidadId == null && x.Unidad == "(sin unidad)" && x.Cantidad == 1);
        Assert.Equal(2, r.PorUnidad.Sum(x => x.Cantidad));
        var cond = Assert.Single(r.PorCondicion, x => x.Etiqueta == "Propiedad");
        Assert.Equal(1, cond.Cantidad);
        Assert.DoesNotContain(r.PorCondicion, x => x.Etiqueta == "Interino");
    }

    [Fact]
    public async Task Dotacion_detalle_trae_activos_con_condicion_y_antiguedad()
    {
        var (a, _) = await DosInstituciones("dotd");
        var filas = await Servicio(a.Inst).DotacionDetalleAsync(a.Inst, Corte);
        Assert.Equal(2, filas.Count);
        var f = Assert.Single(filas, x => x.Identificacion == "rep-a-dotd-1");
        Assert.Equal("Ana Mora Rojas", f.Nombre);
        Assert.Equal("Unidad rep-a-dotd", f.Unidad);
        Assert.Equal("Propiedad", f.Condicion);
        Assert.Equal("Activo", f.Estado);
        Assert.Equal(6, f.AntiguedadAnios);
        Assert.Equal(5, f.AntiguedadMeses);
        var g = Assert.Single(filas, x => x.Identificacion == "rep-a-dotd-2");
        Assert.Equal("(sin unidad)", g.Unidad);
        Assert.Equal("", g.Condicion);
    }

    [Fact]
    public async Task Permisos_agrupa_aprobadas_del_anio_por_tipo()
    {
        var (a, _) = await DosInstituciones("per");
        var r = await Servicio(a.Inst).PermisosAsync(a.Inst, 2026);
        Assert.Equal(2, r.PorTipo.Count);
        var d = Assert.Single(r.PorTipo, x => x.Tipo == "Dias rep-a-per");
        Assert.Equal(5m, d.Cantidad); // 2 + 3, ignora rechazada/cancelada y 2025
        Assert.Equal(2, d.Solicitudes);
        Assert.Equal("Dias", d.UnidadMedida);
        var h = Assert.Single(r.PorTipo, x => x.Tipo == "Horas rep-a-per");
        Assert.Equal(2.5m, h.Cantidad);
        Assert.Equal("Horas", h.UnidadMedida);
        Assert.Equal(3, r.PorEstado.Single(x => x.Etiqueta == "Aprobada").Cantidad);
        Assert.Equal(1, r.PorEstado.Single(x => x.Etiqueta == "Rechazada").Cantidad);
        Assert.Equal(1, r.PorEstado.Single(x => x.Etiqueta == "Cancelada").Cantidad);
    }

    [Fact]
    public async Task Permisos_detalle_formatea_periodo()
    {
        var (a, _) = await DosInstituciones("perd");
        var filas = await Servicio(a.Inst).PermisosDetalleAsync(a.Inst, 2026);
        Assert.Equal(5, filas.Count);
        Assert.Contains(filas, x => x.Periodo == "2026-03-02 a 2026-03-03" && x.Estado == "Aprobada");
        Assert.Contains(filas, x => x.Periodo == "2026-02-03 08:00-10:30" && x.UnidadMedida == "Horas");
    }

    [Fact]
    public async Task Incapacidades_agrupa_registradas_del_anio()
    {
        var (a, _) = await DosInstituciones("inc");
        var r = await Servicio(a.Inst).IncapacidadesAsync(a.Inst, 2026);
        var g = Assert.Single(r.PorTipo);
        Assert.Equal("Enf rep-a-inc", g.Tipo);
        Assert.Equal("CCSS", g.Emisora);
        Assert.Equal(2, g.Cantidad);
        Assert.Equal(7, g.Dias); // 3 + 4; ignora anulada y 2025
        var det = await Servicio(a.Inst).IncapacidadesDetalleAsync(a.Inst, 2026);
        Assert.Equal(3, det.Count);
        Assert.Contains(det, x => x.Estado == "Anulada");
    }

    [Fact]
    public async Task Atestados_cuenta_por_estado_sobre_los_cinco_tipos()
    {
        var (a, _) = await DosInstituciones("ate");
        var r = await Servicio(a.Inst).AtestadosAsync(a.Inst);
        Assert.Equal(2, r.PorEstado.Single(x => x.Etiqueta == "Pendiente").Cantidad);
        Assert.Equal(1, r.PorEstado.Single(x => x.Etiqueta == "EnRevision").Cantidad);
        Assert.Equal(1, r.PorEstado.Single(x => x.Etiqueta == "Verificado").Cantidad);
        Assert.Equal(1, r.PorEstado.Single(x => x.Etiqueta == "Rechazado").Cantidad);
        Assert.Equal(3, r.TotalPendientes);
        var det = await Servicio(a.Inst).AtestadosDetalleAsync(a.Inst);
        Assert.Equal(3, det.Count);
        Assert.Contains(det, x => x.Tipo == "Grado academico" && x.Identificacion == "rep-a-ate-1" && x.Estado == "Pendiente");
        Assert.Contains(det, x => x.Tipo == "Certificacion" && x.Estado == "EnRevision");
        Assert.Contains(det, x => x.Tipo == "Idioma" && x.Nombre == "Beto Mora Rojas");
    }

    [Fact]
    public async Task Aislamiento_A_no_ve_filas_de_B()
    {
        var (a, b) = await DosInstituciones("iso");
        var sa = Servicio(a.Inst);
        var dot = await sa.DotacionAsync(a.Inst, Corte);
        Assert.Equal(2, dot.TotalActivos);
        Assert.DoesNotContain(dot.PorUnidad, x => x.UnidadId == b.UnidadId);
        Assert.All(await sa.DotacionDetalleAsync(a.Inst, Corte), x => Assert.StartsWith("rep-a-iso", x.Identificacion));
        var per = await sa.PermisosAsync(a.Inst, 2026);
        Assert.Equal(5m, per.PorTipo.Single(x => x.UnidadMedida == "Dias").Cantidad); // B suma 2*10+3
        Assert.All(await sa.PermisosDetalleAsync(a.Inst, 2026), x => Assert.StartsWith("rep-a-iso", x.Identificacion));
        Assert.Equal(7, (await sa.IncapacidadesAsync(a.Inst, 2026)).PorTipo.Single().Dias);
        Assert.All(await sa.IncapacidadesDetalleAsync(a.Inst, 2026), x => Assert.StartsWith("rep-a-iso", x.Identificacion));
        Assert.Equal(3, (await sa.AtestadosAsync(a.Inst)).TotalPendientes);
        Assert.All(await sa.AtestadosDetalleAsync(a.Inst), x => Assert.StartsWith("rep-a-iso", x.Identificacion));

        // Pidiendo B con el contexto de A no se ve nada de B (RLS y filtro explicito).
        var cruzado = await sa.DotacionAsync(b.Inst, Corte);
        Assert.Equal(0, cruzado.TotalActivos);
        Assert.Empty(await sa.PermisosDetalleAsync(b.Inst, 2026));
    }
}
