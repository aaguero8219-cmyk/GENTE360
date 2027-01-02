using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 33.2 Task 4 (R1, R2, R3, R14): insumos de Gente 360 por nombramiento y reporte de datos faltantes antes del primer
/// calculo, sobre las tablas de main. La escala manda (D1): sin escala aprobada se informa escala_sin_monto y no se compara; con
/// un doble de la escala, la diferencia con la plaza es una Alerta, nunca un bloqueo. Ningun mensaje lleva montos ni datos del
/// dependiente (Review Focus 5).
/// </summary>
public class DatosFaltantesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly SemillaInsumos _s = new(pg);
    private static readonly DateOnly Fecha = SemillaInsumos.Fecha;

    private sealed class EscalaFija(decimal monto) : IEscalaSalarial
    {
        public Task<MontoEscala?> MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct) =>
            Task.FromResult<MontoEscala?>(new MontoEscala(monto, TipoCategoriaSalarial.BaseMasPluses, new DateOnly(2027, 1, 1)));
    }

    private sealed record DatoDto(string Codigo, string Severidad, long? PersonaId, string? Persona, string Mensaje, string? Referencia);

    private async Task<T> ConServicio<T>(long inst, Func<IServiceProvider, Task<T>> uso, IEscalaSalarial? escala = null)
    {
        await using var fabrica = new FabricaApi(pg.CadenaApp);
        // El doble se registra en la fabrica (el Inc 32 reemplazara el registro real de la escala en Program.cs).
        await using var app = escala is null
            ? (WebApplicationFactory<Program>)fabrica
            : fabrica.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped(_ => escala)));
        using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        return await uso(scope.ServiceProvider);
    }

    private Task<IReadOnlyList<DatoFaltante>> Reporte(long inst, DateOnly? fecha = null, IEscalaSalarial? escala = null) =>
        ConServicio(inst, sp => sp.GetRequiredService<IReporteDatosFaltantes>().GenerarAsync(inst, fecha ?? Fecha, default), escala);

    private static List<DatoFaltante> De(IEnumerable<DatoFaltante> r, long persona) => r.Where(x => x.PersonaId == persona).ToList();

    [Fact]
    public async Task Persona_completa_no_tiene_bloqueos()
    {
        var e = await _s.Institucion("df-completa");
        await _s.Periodo(e);
        var p = await _s.Persona(e);

        var r = await Reporte(e.Inst);
        Assert.DoesNotContain(r, x => x.Severidad == SeveridadDato.Bloquea);
        var unico = Assert.Single(r);
        Assert.Equal(("escala_sin_monto", SeveridadDato.Alerta, p.Id), (unico.Codigo, unico.Severidad, unico.PersonaId));

        // y por HTTP (planilla.ver), con la severidad como texto
        var http = await e.CVer.GetAsync("/planillas/datos-faltantes?fecha=2027-03-15");
        Assert.Equal(HttpStatusCode.OK, http.StatusCode);
        var texto = await http.Content.ReadAsStringAsync();
        Assert.Contains("escala_sin_monto", texto);
        Assert.Contains("\"Alerta\"", texto);
    }

    [Fact]
    public async Task Escala_inexistente_se_informa_sin_comparar()
    {
        var e = await _s.Institucion("df-sinescala");
        await _s.Periodo(e);
        var p = await _s.Persona(e);

        var r = De(await Reporte(e.Inst), p.Id);
        Assert.Contains(r, x => x.Codigo == "escala_sin_monto" && x.Severidad == SeveridadDato.Alerta);
        Assert.DoesNotContain(r, x => x.Codigo == "diferencia_plaza_escala");
    }

    [Fact]
    public async Task Con_escala_distinta_se_informa_y_no_bloquea()
    {
        var e = await _s.Institucion("df-difescala");
        await _s.Periodo(e);
        var p = await _s.Persona(e);
        var sinMonto = await _s.Persona(e, new SemillaInsumos.Opciones(ConHistorial: false, MontoEnPlaza: false));

        var r = De(await Reporte(e.Inst, escala: new EscalaFija(900333.00m)), p.Id);
        var dif = Assert.Single(r);
        Assert.Equal(("diferencia_plaza_escala", SeveridadDato.Alerta), (dif.Codigo, dif.Severidad));
        Assert.Contains("se usar\u00e1 la escala", dif.Mensaje);
        Assert.DoesNotContain(r, x => x.Codigo == "escala_sin_monto");

        // misma cifra en la escala que en la plaza: nada que informar
        Assert.Empty(De(await Reporte(e.Inst, escala: new EscalaFija(SemillaInsumos.MontoMovimiento)), p.Id));

        // plaza sin monto alguno: mensajes claros (no "se tomo el monto de la plaza" ni "no coincide"), y sigue sin bloquear
        var r2 = De(await Reporte(e.Inst, escala: new EscalaFija(900333.00m)), sinMonto.Id);
        Assert.DoesNotContain(r2, x => x.Severidad == SeveridadDato.Bloquea);
        Assert.Contains("ni monto registrado", Assert.Single(r2, x => x.Codigo == "plaza_sin_historial").Mensaje);
        Assert.Contains("no tiene monto registrado", Assert.Single(r2, x => x.Codigo == "diferencia_plaza_escala").Mensaje);
    }

    [Fact]
    public async Task Monto_de_la_plaza_sale_del_ultimo_movimiento_a_la_fecha()
    {
        var e = await _s.Institucion("df-movs");
        await _s.Periodo(e);
        var p = await _s.Persona(e);
        await _s.Movimiento(e, p.PlazaId!.Value, new DateOnly(2027, 7, 1), 910444.00m);
        var sinHistorial = await _s.Persona(e, new SemillaInsumos.Opciones(ConHistorial: false));

        var insumos = await ConServicio(e.Inst, sp => sp.GetRequiredService<IFuenteInsumos>().NombramientosVigentesAsync(e.Inst, new DateOnly(2027, 3, 31), default));
        var a = Assert.Single(insumos, x => x.PersonaId == p.Id);
        Assert.Equal((SemillaInsumos.MontoMovimiento, true), (a.MontoBasePlaza, a.MontoDesdeHistorial));
        Assert.Equal((p.NombramientoId, p.PlazaId, p.CategoriaId, (TipoCategoriaSalarial?)TipoCategoriaSalarial.BaseMasPluses),
            (a.NombramientoId, a.PlazaId, a.CategoriaSalarialId, a.TipoCategoria));
        var despues = await ConServicio(e.Inst, sp => sp.GetRequiredService<IFuenteInsumos>().NombramientosVigentesAsync(e.Inst, new DateOnly(2027, 7, 1), default));
        Assert.Equal(910444.00m, Assert.Single(despues, x => x.PersonaId == p.Id).MontoBasePlaza);

        var b = Assert.Single(insumos, x => x.PersonaId == sinHistorial.Id);
        Assert.Equal((SemillaInsumos.MontoPlaza, false), (b.MontoBasePlaza, b.MontoDesdeHistorial));
        var r = De(await Reporte(e.Inst), sinHistorial.Id);
        Assert.Contains(r, x => x.Codigo == "plaza_sin_historial" && x.Severidad == SeveridadDato.Alerta);
    }

    public static TheoryData<string> Bloqueantes => new()
    {
        "sin_calendario", "nombramiento_sin_plaza", "plaza_sin_categoria", "jornada_sin_catalogo", "sin_perfil_pago",
        "componente_concepto_no_vigente", "componente_excluido_global", "sin_cuenta", "novedad_con_error",
    };

    [Theory]
    [MemberData(nameof(Bloqueantes))]
    public async Task Cada_codigo_bloqueante_aparece_cuando_falta_su_dato(string codigo)
    {
        var e = await _s.Institucion("df-b-" + codigo.Replace("_", ""));
        if (codigo != "sin_calendario") await _s.Periodo(e);
        var o = codigo switch
        {
            "nombramiento_sin_plaza" => new SemillaInsumos.Opciones(ConPlaza: false),
            "plaza_sin_categoria" => new SemillaInsumos.Opciones(ConCategoria: false),
            "jornada_sin_catalogo" => new SemillaInsumos.Opciones(ConJornada: false),
            "sin_perfil_pago" => new SemillaInsumos.Opciones(ConPerfil: false),
            "sin_cuenta" => new SemillaInsumos.Opciones(ConCuenta: false),
            "componente_excluido_global" => new SemillaInsumos.Opciones(Esquema: "Global", TipoCategoria: TipoCategoriaSalarial.Global),
            _ => new SemillaInsumos.Opciones(),
        };
        var p = await _s.Persona(e, o);
        if (codigo == "componente_concepto_no_vigente") await _s.Componente(e, p.Id, (await _s.Plus(e, conVersion: false)).Plus);
        if (codigo == "componente_excluido_global") await _s.Componente(e, p.Id, (await _s.Plus(e, permiteGlobal: false)).Plus);
        if (codigo == "novedad_con_error") await _s.NovedadError(e, p.Id, new DateOnly(2027, 2, 1));

        var r = await Reporte(e.Inst);
        var bloqueos = r.Where(x => x.Severidad == SeveridadDato.Bloquea).ToList();
        var b = Assert.Single(bloqueos);
        Assert.Equal(codigo, b.Codigo);
        Assert.Equal(codigo == "sin_calendario" ? null : p.Id, b.PersonaId);
        Assert.False(string.IsNullOrWhiteSpace(b.Mensaje));
    }

    [Fact]
    public async Task Alertas_de_perfil_carrera_cuenta_credito_y_novedades()
    {
        var e = await _s.Institucion("df-alertas");
        await _s.Periodo(e);
        var p = await _s.Persona(e, new SemillaInsumos.Opciones(Esquema: "Global"));
        await _s.Cuenta(e, p.Id, "Propuesto");
        await _s.NovedadCarrera(e, p.Id, new DateOnly(2027, 2, 1));
        var nov = await _s.NovedadManualPropuesta(e, p.Id, new DateOnly(2027, 3, 1));
        await _s.NovedadManualPropuesta(e, p.Id, new DateOnly(2027, 4, 1)); // rige despues de la fecha: no se informa
        await _s.Dependiente(e, p.Id, "1-1111-1111");
        var credito = await _s.Credito(e, p.Id, "1-1111-1111", "Propuesto");

        var r = De(await Reporte(e.Inst), p.Id);
        Assert.DoesNotContain(r, x => x.Severidad == SeveridadDato.Bloquea);
        Assert.Equal(new[] { "carrera_con_global", "credito_por_validar", "cuenta_por_revisar", "escala_sin_monto", "novedad_sin_aprobar", "perfil_distinto_de_categoria" },
            r.Select(x => x.Codigo).Order(StringComparer.Ordinal));
        Assert.Equal(nov.ToString(), Assert.Single(r, x => x.Codigo == "novedad_sin_aprobar").Referencia);
        Assert.Equal(credito.ToString(), Assert.Single(r, x => x.Codigo == "credito_por_validar").Referencia);
    }

    [Fact]
    public async Task Credito_duplicado_marca_a_ambas_personas()
    {
        var e = await _s.Institucion("df-dup");
        await _s.Periodo(e);
        var a = await _s.Persona(e);
        var b = await _s.Persona(e);
        var c = await _s.Persona(e);
        await _s.Dependiente(e, a.Id, "HIJO-COMUN-1");
        await _s.Dependiente(e, b.Id, "hijo comun 1"); // misma identificacion normalizada
        await _s.Dependiente(e, c.Id, "HIJO-UNICO-2");
        var ca = await _s.Credito(e, a.Id, "HIJO-COMUN-1");
        var cb = await _s.Credito(e, b.Id, "HIJO-COMUN-1");
        await _s.Credito(e, c.Id, "HIJO-UNICO-2");

        var r = await Reporte(e.Inst);
        var dup = r.Where(x => x.Codigo == "credito_duplicado").ToList();
        Assert.Equal(new[] { a.Id, b.Id }, dup.Select(x => x.PersonaId!.Value).Order());
        Assert.Equal(new[] { ca.ToString(), cb.ToString() }, dup.Select(x => x.Referencia!).Order(StringComparer.Ordinal));
        Assert.All(dup, x => Assert.Equal(SeveridadDato.Alerta, x.Severidad));
        Assert.DoesNotContain(r, x => x.Codigo == "credito_dependiente_sin_registro");
    }

    [Fact]
    public async Task Credito_sin_dependiente_activo_solo_alerta()
    {
        var e = await _s.Institucion("df-sindep");
        await _s.Periodo(e);
        var p = await _s.Persona(e);
        var dep = await _s.Dependiente(e, p.Id, "2-2222-2222");
        var credito = await _s.Credito(e, p.Id, "2-2222-2222");
        Assert.DoesNotContain(De(await Reporte(e.Inst), p.Id), x => x.Codigo == "credito_dependiente_sin_registro");

        // el expediente da de baja al dependiente: se alerta y el credito sigue aprobado y abierto (no se cierra nada)
        await _s.Ejecutar("UPDATE dependiente_familiar SET activo = false WHERE id = @d", ("d", dep));
        var r = De(await Reporte(e.Inst), p.Id);
        Assert.DoesNotContain(r, x => x.Severidad == SeveridadDato.Bloquea);
        var x = Assert.Single(r, x => x.Codigo == "credito_dependiente_sin_registro");
        Assert.Equal((SeveridadDato.Alerta, credito.ToString()), (x.Severidad, x.Referencia));
        Assert.Equal("Aprobado|", await _s.Escalar<string>(
            "SELECT estado || '|' || coalesce(vigente_hasta::text, '') FROM planilla.credito_fiscal WHERE id = @c", ("c", credito)));
    }

    [Fact]
    public async Task Reporte_no_incluye_montos_ni_datos_del_dependiente()
    {
        var e = await _s.Institucion("df-montos");
        var p = await _s.Persona(e, new SemillaInsumos.Opciones(ConPerfil: false, ConCuenta: false));
        var q = await _s.Persona(e, new SemillaInsumos.Opciones(ConHistorial: false, Esquema: "Global"));
        await _s.NovedadManualPropuesta(e, p.Id, new DateOnly(2027, 3, 1));
        await _s.Componente(e, p.Id, (await _s.Plus(e, conVersion: false)).Plus);
        // creditos duplicados, uno propuesto y uno sin dependiente activo, con identificacion y nombre reconocibles
        await _s.Dependiente(e, p.Id, "QZX-1", "Dependiente Secreto");
        await _s.Dependiente(e, q.Id, "QZX-1", "Dependiente Secreto");
        await _s.Credito(e, p.Id, "QZX-1");
        await _s.Credito(e, q.Id, "QZX-1");
        await _s.Credito(e, q.Id, "QZY-2");
        await _s.Credito(e, p.Id, "QZW-3", "Propuesto");

        var r = await Reporte(e.Inst, escala: new EscalaFija(900333.00m));
        foreach (var codigo in new[] { "diferencia_plaza_escala", "plaza_sin_historial", "credito_duplicado", "credito_dependiente_sin_registro",
                     "credito_por_validar", "novedad_sin_aprobar", "componente_concepto_no_vigente" })
            Assert.Contains(r, x => x.Codigo == codigo);
        foreach (var cifra in new[] { "850222", "850.222", "850 222", "999111", "999.111", "900333", "900.333", "777333", "777.333", "45678", "45.678" })
            Assert.All(r, x => Assert.DoesNotContain(cifra, x.Mensaje));
        foreach (var dato in new[] { "QZX", "QZY", "QZW", "Secreto" })
            Assert.All(r, x => Assert.DoesNotContain(dato, $"{x.Mensaje}|{x.Referencia}|{x.Persona}", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Otra_institucion_y_admin_sin_permiso_no_ven_el_reporte()
    {
        var e = await _s.Institucion("df-periodo");
        var periodo = await _s.Periodo(e);
        var p = await _s.Persona(e, new SemillaInsumos.Opciones(VigenciaDesde: new DateOnly(2027, 3, 21))); // empieza despues del corte (20/03)

        // con periodoId se usa su corte de novedades
        var lista = (await e.CVer.GetFromJsonAsync<List<DatoDto>>($"/planillas/datos-faltantes?periodoId={periodo}"))!;
        Assert.DoesNotContain(lista, x => x.PersonaId == p.Id);
        lista = (await e.CVer.GetFromJsonAsync<List<DatoDto>>("/planillas/datos-faltantes?fecha=2027-03-25"))!;
        Assert.Contains(lista, x => x.PersonaId == p.Id);

        var otra = await _s.Institucion("df-periodo-otra");
        Assert.Equal(HttpStatusCode.NotFound, (await otra.CVer.GetAsync($"/planillas/datos-faltantes?periodoId={periodo}")).StatusCode);
        var ajeno = (await otra.CVer.GetFromJsonAsync<List<DatoDto>>("/planillas/datos-faltantes?fecha=2027-03-25"))!;
        Assert.DoesNotContain(ajeno, x => x.PersonaId == p.Id);

        // administracion sin el permiso reservado planilla.ver: 403 (no hay bypass)
        var admin = e.D.Cliente(await e.D.Usuario(e.Inst, "adm@df-periodo.test", admin: true), e.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/planillas/datos-faltantes?fecha=2027-03-25")).StatusCode);
    }

    [Fact]
    public async Task persona_sin_accion_de_la_escala_vigente_es_alerta()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var fecha = SemillaAumentoEscala.A2.AddDays(5);

        var antes = (await s.EnAlcance<IReporteDatosFaltantes, IReadOnlyList<DatoFaltante>>(m.Inst, r => r.GenerarAsync(m.Inst, fecha, default)))
            .Where(x => x.Codigo == "sin_accion_de_escala").ToList();
        Assert.Equal(m.Personas.Select(p => p.Id).Order(), antes.Select(x => x.PersonaId!.Value).Order());
        Assert.All(antes, x => Assert.Equal(SeveridadDato.Alerta, x.Severidad));
        Assert.All(antes, x => Assert.Equal("La persona no tiene acci\u00f3n de personal de la escala n\u00famero 2.", x.Mensaje));
        Assert.Equal(m.P1.NombramientoId.ToString(), antes.Single(x => x.PersonaId == m.P1.Id).Referencia);

        var g = await s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst, x => x.GenerarAsync(m.Inst, m.Escala2, m.Calc, default));
        Assert.Equal(4, g.Generadas);

        var despues = await s.EnAlcance<IReporteDatosFaltantes, IReadOnlyList<DatoFaltante>>(m.Inst, r => r.GenerarAsync(m.Inst, fecha, default));
        Assert.DoesNotContain(despues, x => x.Codigo == "sin_accion_de_escala");
    }
}
