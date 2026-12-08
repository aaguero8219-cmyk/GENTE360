using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Solicitud de horas extra (Task 4): creacion por jefatura, calculo, snapshots y snapshot de cadena.</summary>
public class HorasExtraSolicitudTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record LineaIn(DateOnly Fecha, decimal Horas);
    private record AltaIn(long PersonaId, string? Justificacion, List<LineaIn>? Lineas);
    private record SolDto(long Id, long PersonaId, long? UnidadId, long ProponentePersonaId, string Estado, int NivelActual,
        decimal TotalHoras, decimal CostoEstimadoTotal, decimal SalarioBaseSnapshot, int DivisorSnapshot);
    private record LineaDto(DateOnly Fecha, decimal Horas, string Tipo, decimal FactorAplicado, decimal CostoEstimado, bool ExcedeTope);
    private record PasoDto(int Orden, long AprobadorPersonaId, string Estado);
    private record DetalleDto(SolDto Solicitud, List<LineaDto> Lineas, List<PasoDto> Cadena);

    private static DateOnly Hoy() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

    /// <summary>Primer lunes al menos 7 dias adelante (el lunes es laborable; sabado = lunes + 5).</summary>
    private static DateOnly Lunes()
    {
        var f = Hoy().AddDays(7);
        while (f.DayOfWeek != DayOfWeek.Monday) f = f.AddDays(1);
        return f;
    }

    private sealed record Mundo(DatosTenant D, long Inst, long Raiz, long Hija, long Otra, long Funcionario, long Jefe, HttpClient ClienteJefe, HttpClient ClienteAdmin);

    private static async Task<long> Unidad(DatosTenant d, long inst, string codigo, long? padre)
    {
        await using var db = d.Admin();
        var u = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo, PadreId = padre };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string numero, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "hes-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Nombramiento vigente; con monto => plaza con MontoBase, sin monto (null) => sin plaza.</summary>
    private static async Task Nombrar(DatosTenant d, long inst, long persona, long? unidad, decimal? monto)
    {
        await using var db = d.Admin();
        long? plazaId = null;
        if (monto is not null)
        {
            var pl = new Plaza
            {
                InstitucionId = inst, Numero = "PL-" + persona, Clase = "P1", Jornada = "Tiempo completo", UnidadId = unidad,
                Condicion = Condicion.Propiedad, MontoBase = monto, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Plazas.Add(pl);
            await db.SaveChangesAsync();
            plazaId = pl.Id;
        }
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "Profesional", Clase = "P1", UnidadId = unidad, PlazaId = plazaId,
            Jornada = "Tiempo completo", Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Jornada L-V 8 h netas (07:00-16:00 con almuerzo 12-13), sabado y domingo no laborables.</summary>
    private static async Task JornadaLV(DatosTenant d, long inst, long persona)
    {
        await using var db = d.Admin();
        var j = new Jornada { InstitucionId = inst, Nombre = "LV", Codigo = "LV" + persona, Activo = true };
        db.Jornadas.Add(j);
        await db.SaveChangesAsync();
        foreach (var ds in Enum.GetValues<DiaSemana>())
        {
            var lab = ds <= DiaSemana.Viernes;
            db.JornadaDias.Add(new JornadaDia
            {
                InstitucionId = inst, JornadaId = j.Id, DiaSemana = ds, EsLaborable = lab,
                HoraEntrada = new TimeOnly(7, 0), HoraSalida = new TimeOnly(16, 0),
                InicioAlmuerzo = new TimeOnly(12, 0), FinAlmuerzo = new TimeOnly(13, 0),
            });
        }
        db.AsignacionesJornada.Add(new AsignacionJornada
        {
            InstitucionId = inst, PersonaId = persona, JornadaId = j.Id, VigenciaDesde = new DateOnly(2020, 1, 1),
        });
        await db.SaveChangesAsync();
    }

    private static async Task Feriado(DatosTenant d, long inst, DateOnly fecha)
    {
        await using var db = d.Admin();
        db.Feriados.Add(new Feriado { InstitucionId = inst, Fecha = fecha, Nombre = "F", Activo = true });
        await db.SaveChangesAsync();
    }

    /// <summary>Cadena de 1 paso configurada en los parametros de la institucion.</summary>
    private static async Task<long> Cadena(DatosTenant d, long inst, long aprobador, bool activa = true, bool conPaso = true)
    {
        await using var db = d.Admin();
        var t = new TipoAprobacionHorasExtra { InstitucionId = inst, Nombre = "C", Codigo = "C" + inst, Activo = activa };
        db.TiposAprobacionHorasExtra.Add(t);
        await db.SaveChangesAsync();
        if (conPaso)
            db.PasosAprobacionHorasExtra.Add(new PasoAprobacionHorasExtra
            { InstitucionId = inst, TipoAprobacionId = t.Id, Orden = 1, AprobadorPersonaId = aprobador });
        db.ParametrosHoraExtra.Add(new ParametrosHoraExtra { InstitucionId = inst, TipoAprobacionId = t.Id });
        await db.SaveChangesAsync();
        return t.Id;
    }

    private async Task<Mundo> Preparar(string codigo, bool conJornada = true, decimal? monto = 960000m, bool conCadena = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var raiz = await Unidad(d, inst, "R", null);
        var hija = await Unidad(d, inst, "H", raiz);
        var otra = await Unidad(d, inst, "O", null);
        var jefe = await Persona(d, inst, "jefe", raiz);
        await Nombrar(d, inst, jefe, raiz, null);
        var func = await Persona(d, inst, "func", hija);
        await Nombrar(d, inst, func, hija, monto);
        if (conJornada) await JornadaLV(d, inst, func);
        var aprobador = await Persona(d, inst, "apr", raiz);
        if (conCadena) await Cadena(d, inst, aprobador);

        var uJefe = await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", jefe);
        var uAdmin = await d.Usuario(inst, "adm@" + codigo + ".test", admin: true);
        var adminPersona = await Persona(d, inst, "adm", raiz);
        await using (var db = d.Admin())
            await db.Usuarios.Where(u => u.Id == uAdmin).ExecuteUpdateAsync(s => s.SetProperty(u => u.PersonaId, adminPersona));
        return new Mundo(d, inst, raiz, hija, otra, func, jefe, d.Cliente(uJefe, inst), d.Cliente(uAdmin, inst));
    }

    private static Task<HttpResponseMessage> Crear(HttpClient c, long persona, params LineaIn[] lineas) =>
        c.PostAsJsonAsync("/horas-extra", new AltaIn(persona, "Cierre de mes", [.. lineas]));

    private static async Task<DetalleDto> Detalle(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<DetalleDto>())!;
    }

    [Fact]
    public async Task Dia_laborable_costo_ordinario_y_cadena_snapshot()
    {
        var m = await Preparar("hes-ord");
        var det = await Detalle(await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 2m)));

        var l = Assert.Single(det.Lineas);
        Assert.Equal("Ordinaria", l.Tipo);
        Assert.Equal(1.5m, l.FactorAplicado);
        Assert.Equal(12000m, l.CostoEstimado); // 960000 / 240 x 1.5 x 2
        Assert.False(l.ExcedeTope);
        Assert.Equal("EnAprobacion", det.Solicitud.Estado);
        Assert.Equal(1, det.Solicitud.NivelActual);
        Assert.Equal(2m, det.Solicitud.TotalHoras);
        Assert.Equal(12000m, det.Solicitud.CostoEstimadoTotal);
        Assert.Equal(m.Jefe, det.Solicitud.ProponentePersonaId);
        var paso = Assert.Single(det.Cadena);
        Assert.Equal((1, "Pendiente"), (paso.Orden, paso.Estado));
    }

    [Fact]
    public async Task Feriado_y_sabado_son_FeriadoDescanso_factor_2()
    {
        var m = await Preparar("hes-fer");
        var feriado = Lunes().AddDays(1); // martes laborable pero feriado
        await Feriado(m.D, m.Inst, feriado);
        var sabado = Lunes().AddDays(5);
        var det = await Detalle(await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(feriado, 1m), new LineaIn(sabado, 2m)));

        Assert.All(det.Lineas, l => { Assert.Equal("FeriadoDescanso", l.Tipo); Assert.Equal(2.0m, l.FactorAplicado); });
        Assert.Equal(8000m, det.Lineas.Single(l => l.Fecha == feriado).CostoEstimado); // 4000 x 2 x 1
        Assert.Equal(16000m, det.Lineas.Single(l => l.Fecha == sabado).CostoEstimado);
        Assert.Equal(24000m, det.Solicitud.CostoEstimadoTotal);
        Assert.Equal(3m, det.Solicitud.TotalHoras);
    }

    [Fact]
    public async Task Sin_salario_base_da_409()
    {
        var sinPlaza = await Preparar("hes-sinplaza", monto: null);
        Assert.Equal(HttpStatusCode.Conflict, (await Crear(sinPlaza.ClienteJefe, sinPlaza.Funcionario, new LineaIn(Lunes(), 1m))).StatusCode);
        var monto0 = await Preparar("hes-monto0", monto: 0m);
        Assert.Equal(HttpStatusCode.Conflict, (await Crear(monto0.ClienteJefe, monto0.Funcionario, new LineaIn(Lunes(), 1m))).StatusCode);
    }

    [Fact]
    public async Task Fecha_pasada_dato_invalido_y_fecha_repetida_dan_400()
    {
        var m = await Preparar("hes-400");
        Assert.Equal(HttpStatusCode.BadRequest, (await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Hoy().AddDays(-1), 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 0m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Crear(m.ClienteJefe, m.Funcionario)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 1m), new LineaIn(Lunes(), 2m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 25m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 1.234m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 99999m))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 24m))).StatusCode);
        var larga = await m.ClienteJefe.PostAsJsonAsync("/horas-extra", new AltaIn(m.Funcionario, new string('a', 1001), [new LineaIn(Lunes(), 1m)]));
        Assert.Equal(HttpStatusCode.BadRequest, larga.StatusCode);
        var sinJust = await m.ClienteJefe.PostAsJsonAsync("/horas-extra", new AltaIn(m.Funcionario, "  ", [new LineaIn(Lunes(), 1m)]));
        Assert.Equal(HttpStatusCode.BadRequest, sinJust.StatusCode);
    }

    [Fact]
    public async Task Sin_jornada_vigente_no_revienta_laborable_LV_y_sin_aviso_de_tope()
    {
        var m = await Preparar("hes-sinjor", conJornada: false);
        var det = await Detalle(await Crear(m.ClienteJefe, m.Funcionario,
            new LineaIn(Lunes(), 2m), new LineaIn(Lunes().AddDays(5), 2m)));
        var lun = det.Lineas.Single(l => l.Fecha == Lunes());
        Assert.Equal("Ordinaria", lun.Tipo);
        Assert.False(lun.ExcedeTope);
        Assert.Equal("FeriadoDescanso", det.Lineas.Single(l => l.Fecha == Lunes().AddDays(5)).Tipo); // sabado
    }

    [Fact]
    public async Task ExcedeTope_cuando_jornada_mas_extra_supera_el_tope()
    {
        var m = await Preparar("hes-tope");
        var det = await Detalle(await Crear(m.ClienteJefe, m.Funcionario,
            new LineaIn(Lunes(), 6m), new LineaIn(Lunes().AddDays(1), 4m)));
        Assert.True(det.Lineas.Single(l => l.Fecha == Lunes()).ExcedeTope);          // 8 + 6 > 12
        Assert.False(det.Lineas.Single(l => l.Fecha == Lunes().AddDays(1)).ExcedeTope); // 8 + 4 = 12
    }

    [Fact]
    public async Task Actor_sin_la_persona_en_su_poblacion_da_403_y_el_admin_pasa()
    {
        var m = await Preparar("hes-403");
        var ajena = await Persona(m.D, m.Inst, "ajena", m.Otra);
        await Nombrar(m.D, m.Inst, ajena, m.Otra, 960000m);
        Assert.Equal(HttpStatusCode.Forbidden, (await Crear(m.ClienteJefe, ajena, new LineaIn(Lunes(), 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Crear(m.ClienteAdmin, ajena, new LineaIn(Lunes(), 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Crear(m.ClienteAdmin, 99999999, new LineaIn(Lunes(), 1m))).StatusCode);
    }

    [Fact]
    public async Task Sin_cadena_activa_la_solicitud_nace_Aprobada()
    {
        var sin = await Preparar("hes-nocad", conCadena: false);
        var d1 = await Detalle(await Crear(sin.ClienteJefe, sin.Funcionario, new LineaIn(Lunes(), 1m)));
        Assert.Equal("Aprobada", d1.Solicitud.Estado);
        Assert.Empty(d1.Cadena);

        // cadena inactiva
        var inact = await Preparar("hes-inact", conCadena: false);
        await Cadena(inact.D, inact.Inst, inact.Jefe, activa: false);
        var d2 = await Detalle(await Crear(inact.ClienteJefe, inact.Funcionario, new LineaIn(Lunes(), 1m)));
        Assert.Equal("Aprobada", d2.Solicitud.Estado);
        Assert.Empty(d2.Cadena);

        // cadena activa pero sin pasos
        var vacia = await Preparar("hes-vacia", conCadena: false);
        await Cadena(vacia.D, vacia.Inst, vacia.Jefe, conPaso: false);
        var d3 = await Detalle(await Crear(vacia.ClienteJefe, vacia.Funcionario, new LineaIn(Lunes(), 1m)));
        Assert.Equal("Aprobada", d3.Solicitud.Estado);
        Assert.Empty(d3.Cadena);
    }

    [Fact]
    public async Task Cabecera_graba_snapshots_de_unidad_salario_y_divisor_y_no_cambian_al_cambiar_la_config()
    {
        var m = await Preparar("hes-snap");
        var det = await Detalle(await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 2m)));
        Assert.Equal(m.Hija, det.Solicitud.UnidadId);
        Assert.Equal(960000m, det.Solicitud.SalarioBaseSnapshot);
        Assert.Equal(240, det.Solicitud.DivisorSnapshot);

        // cambia la plaza y los parametros: la solicitud ya creada conserva su snapshot
        await using (var db = m.D.Admin())
        {
            await db.Plazas.Where(p => p.InstitucionId == m.Inst).ExecuteUpdateAsync(s => s.SetProperty(p => p.MontoBase, 1m));
            await db.ParametrosHoraExtra.Where(p => p.InstitucionId == m.Inst).ExecuteUpdateAsync(s => s.SetProperty(p => p.DivisorHoras, 100));
        }
        var rel = (await m.ClienteJefe.GetFromJsonAsync<DetalleDto>($"/horas-extra/{det.Solicitud.Id}"))!;
        Assert.Equal(960000m, rel.Solicitud.SalarioBaseSnapshot);
        Assert.Equal(240, rel.Solicitud.DivisorSnapshot);
        Assert.Equal(12000m, rel.Lineas.Single().CostoEstimado);
    }

    [Fact]
    public async Task Listar_y_detalle_respetan_proponente_admin_e_institucion()
    {
        var m = await Preparar("hes-lst");
        var det = await Detalle(await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 1m)));

        var mias = (await m.ClienteJefe.GetFromJsonAsync<List<SolDto>>("/horas-extra"))!;
        Assert.Equal(det.Solicitud.Id, Assert.Single(mias).Id);
        var todas = (await m.ClienteAdmin.GetFromJsonAsync<List<SolDto>>("/horas-extra"))!;
        Assert.Contains(todas, s => s.Id == det.Solicitud.Id);

        // otro usuario sin relacion: no la ve ni en el listado ni en el detalle
        var otro = await Persona(m.D, m.Inst, "otro", m.Otra);
        var cOtro = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "otro@hes-lst.test", otro), m.Inst);
        Assert.Empty((await cOtro.GetFromJsonAsync<List<SolDto>>("/horas-extra"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await cOtro.GetAsync($"/horas-extra/{det.Solicitud.Id}")).StatusCode);

        // otra institucion no la ve
        var m2 = await Preparar("hes-lst2");
        Assert.Equal(HttpStatusCode.NotFound, (await m2.ClienteAdmin.GetAsync($"/horas-extra/{det.Solicitud.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.ClienteAdmin.GetAsync("/horas-extra/99999999")).StatusCode);
    }

    [Fact]
    public async Task Actor_sin_persona_ligada_da_409()
    {
        var m = await Preparar("hes-409");
        var u = await m.D.Usuario(m.Inst, "sinp@hes-409.test", admin: true);
        var c = m.D.Cliente(u, m.Inst);
        Assert.Equal(HttpStatusCode.Conflict, (await Crear(c, m.Funcionario, new LineaIn(Lunes(), 1m))).StatusCode);
    }

    // ---- Vista previa (POST /horas-extra/estimar): mismo calculo que crear, sin persistir ----

    private record LineaEstDto(DateOnly Fecha, decimal Horas, string Tipo, decimal FactorAplicado, decimal CostoEstimado, bool ExcedeTope);
    private record EstDto(bool SinSalarioBase, List<LineaEstDto> Lineas, decimal TotalHoras, decimal CostoEstimadoTotal);
    private record EstIn(long PersonaId, List<LineaIn> Lineas);

    private static Task<HttpResponseMessage> Estimar(HttpClient c, long persona, params LineaIn[] lineas) =>
        c.PostAsJsonAsync("/horas-extra/estimar", new EstIn(persona, [.. lineas]));

    private static async Task<int> Filas(Mundo m)
    {
        await using var db = m.D.Admin();
        return await db.SolicitudesHoraExtra.CountAsync(x => x.InstitucionId == m.Inst)
            + await db.DetallesHoraExtra.CountAsync(x => x.InstitucionId == m.Inst);
    }

    [Fact]
    public async Task Estimar_devuelve_tipo_costo_y_tope_por_linea_reflejando_feriado_y_jornada_sin_persistir()
    {
        var m = await Preparar("hes-est");
        var feriado = Lunes().AddDays(1);
        await Feriado(m.D, m.Inst, feriado);
        var r = await Estimar(m.ClienteJefe, m.Funcionario,
            new LineaIn(Lunes(), 6m), new LineaIn(feriado, 1m), new LineaIn(Lunes().AddDays(2), 4m));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var e = (await r.Content.ReadFromJsonAsync<EstDto>())!;
        Assert.False(e.SinSalarioBase);
        var lun = e.Lineas.Single(l => l.Fecha == Lunes());
        Assert.Equal(("Ordinaria", 1.5m, 36000m, true), (lun.Tipo, lun.FactorAplicado, lun.CostoEstimado, lun.ExcedeTope)); // 4000 x 1.5 x 6; 8 + 6 > 12
        var fer = e.Lineas.Single(l => l.Fecha == feriado);
        Assert.Equal(("FeriadoDescanso", 2.0m, 8000m), (fer.Tipo, fer.FactorAplicado, fer.CostoEstimado));
        Assert.False(e.Lineas.Single(l => l.Fecha == Lunes().AddDays(2)).ExcedeTope); // 8 + 4 = 12
        Assert.Equal(11m, e.TotalHoras);
        Assert.Equal(e.Lineas.Sum(l => l.CostoEstimado), e.CostoEstimadoTotal);
        Assert.Equal(0, await Filas(m)); // no persistio nada
    }

    [Fact]
    public async Task Estimar_coincide_con_lo_que_crear_persiste()
    {
        var m = await Preparar("hes-estigual");
        var e = (await (await Estimar(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 2m), new LineaIn(Lunes().AddDays(5), 3m)))
            .Content.ReadFromJsonAsync<EstDto>())!;
        var det = await Detalle(await Crear(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 2m), new LineaIn(Lunes().AddDays(5), 3m)));
        Assert.Equal(det.Solicitud.CostoEstimadoTotal, e.CostoEstimadoTotal);
        foreach (var l in det.Lineas)
        {
            var x = e.Lineas.Single(y => y.Fecha == l.Fecha);
            Assert.Equal((l.Tipo, l.FactorAplicado, l.CostoEstimado, l.ExcedeTope), (x.Tipo, x.FactorAplicado, x.CostoEstimado, x.ExcedeTope));
        }
    }

    [Fact]
    public async Task Estimar_sin_salario_base_marca_SinSalarioBase_sin_costos()
    {
        var m = await Preparar("hes-estsin", monto: null);
        var r = await Estimar(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 2m));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var e = (await r.Content.ReadFromJsonAsync<EstDto>())!;
        Assert.True(e.SinSalarioBase);
        Assert.Empty(e.Lineas);
        Assert.Equal(0m, e.CostoEstimadoTotal);
        Assert.Equal(0, await Filas(m));
    }

    [Fact]
    public async Task Estimar_respeta_poblacion_y_valida_entrada()
    {
        var m = await Preparar("hes-estpob");
        var ajena = await Persona(m.D, m.Inst, "ajena", m.Otra);
        await Nombrar(m.D, m.Inst, ajena, m.Otra, 960000m);
        Assert.Equal(HttpStatusCode.Forbidden, (await Estimar(m.ClienteJefe, ajena, new LineaIn(Lunes(), 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Estimar(m.ClienteAdmin, ajena, new LineaIn(Lunes(), 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Estimar(m.ClienteJefe, m.Funcionario)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Estimar(m.ClienteJefe, m.Funcionario, new LineaIn(Hoy().AddDays(-1), 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Estimar(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 1m), new LineaIn(Lunes(), 2m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Estimar(m.ClienteJefe, m.Funcionario, new LineaIn(Lunes(), 25m))).StatusCode);
    }
}
