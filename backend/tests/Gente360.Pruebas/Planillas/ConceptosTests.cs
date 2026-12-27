using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 28, conceptos versionados: el concepto (codigo, nombre, naturaleza) es estable; todo lo versionable (los cuatro
/// efectos, salario global, tipo de calculo, parametro, orden, norma, vigencia) vive en concepto_version. Cada version
/// nace Propuesta y la aprueba OTRA persona con planilla.revisar; al aprobar se cierra la vigencia de la anterior y se
/// conserva. Una sola version propuesta a la vez por concepto. Cada prueba usa instituciones y codigos propios.
/// </summary>
public class ConceptosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const long PlataformaPropone = 930001;
    private const long PlataformaAprueba = 930002;

    private sealed record VersionDto(long Id, int Version, bool Cotiza, bool GravaRenta, bool SumaAguinaldo, bool SumaSalarioEscolar,
        bool PermiteSalarioGlobal, string TipoCalculo, string? ParametroCodigo, int Orden, string Norma, DateOnly VigenteDesde,
        DateOnly? VigenteHasta, string Estado, long PropuestoPor, long? ResueltoPor);
    private sealed record ConceptoDto(long Id, string Codigo, string Nombre, string Naturaleza, List<VersionDto> Versiones, VersionDto? Vigente);
    private sealed record PendienteDto(string Codigo, string Mensaje, string? Referencia);

    private static string Codigo(string prefijo) => (prefijo + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    /// <summary>Cuerpo completo de alta; cada prueba quita o cambia lo que necesita.</summary>
    private static Dictionary<string, object?> Alta(string codigo, string desde = "2040-01-01") => new()
    {
        ["codigo"] = codigo, ["nombre"] = "Salario base", ["naturaleza"] = "Pago",
        ["cotiza"] = true, ["gravaRenta"] = true, ["sumaAguinaldo"] = true, ["sumaSalarioEscolar"] = false,
        ["permiteSalarioGlobal"] = false, ["tipoCalculo"] = "MontoMensual", ["parametroCodigo"] = null, ["orden"] = 10,
        ["norma"] = "Ley de Salarios de la Administracion Publica art. 1", ["vigenteDesde"] = desde, ["vigenteHasta"] = null,
    };

    private static Dictionary<string, object?> Version(string desde, bool cotiza = true) => new()
    {
        ["cotiza"] = cotiza, ["gravaRenta"] = true, ["sumaAguinaldo"] = true, ["sumaSalarioEscolar"] = false,
        ["permiteSalarioGlobal"] = false, ["tipoCalculo"] = "MontoMensual", ["orden"] = 10,
        ["norma"] = "Reforma art. 2", ["vigenteDesde"] = desde,
    };

    private HttpClient Plataforma(long actor)
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", actor.ToString());
        c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        return c;
    }

    private static async Task<long> InstitucionActiva(DatosTenant d, string codigo)
    {
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        return inst;
    }

    /// <summary>Institucion activa con quien propone (ver+configurar) y quien revisa (ver+revisar).</summary>
    private async Task<(DatosTenant D, long Inst, HttpClient Propone, HttpClient Revisa, long ProponeId)> Escenario(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, codigo);
        var propone = await d.UsuarioPlanilla(inst, $"prop@{codigo}.test", "ver", "configurar");
        var revisa = await d.UsuarioPlanilla(inst, $"rev@{codigo}.test", "ver", "revisar");
        return (d, inst, d.Cliente(propone, inst), d.Cliente(revisa, inst), propone);
    }

    private static async Task<ConceptoDto> Crear(HttpClient c, object cuerpo)
    {
        var r = await c.PostAsJsonAsync("/planillas/conceptos", cuerpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<ConceptoDto>())!;
    }

    private static async Task<VersionDto> NuevaVersion(HttpClient c, long concepto, object cuerpo)
    {
        var r = await c.PostAsJsonAsync($"/planillas/conceptos/{concepto}/versiones", cuerpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<VersionDto>())!;
    }

    private static async Task Aprobar(HttpClient c, long version) =>
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync($"/planillas/conceptos/versiones/{version}/aprobar", null)).StatusCode);

    private static async Task<ConceptoDto> Obtener(HttpClient c, long id, string? fecha = null) =>
        (await c.GetFromJsonAsync<ConceptoDto>($"/planillas/conceptos/{id}" + (fecha is null ? "" : $"?fecha={fecha}")))!;

    private static async Task<List<ConceptoDto>> Listar(HttpClient c) =>
        (await c.GetFromJsonAsync<List<ConceptoDto>>("/planillas/conceptos"))!;

    private async Task<NpgsqlConnection> ConexionApp(long institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    [Fact]
    public async Task Crear_concepto_exige_los_cuatro_efectos_y_la_norma()
    {
        var (d, inst, c, _, propone) = await Escenario("con-efe");
        var codigo = Codigo("EFE");

        // Cada efecto (y salario global) ausente o null: 400, nunca false por omision.
        foreach (var campo in new[] { "cotiza", "gravaRenta", "sumaAguinaldo", "sumaSalarioEscolar", "permiteSalarioGlobal" })
        {
            var nulo = Alta(codigo);
            nulo[campo] = null;
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/planillas/conceptos", nulo)).StatusCode);
            var ausente = Alta(codigo);
            ausente.Remove(campo);
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/planillas/conceptos", ausente)).StatusCode);
        }
        foreach (var norma in new[] { null, "", "   " })
        {
            var sinNorma = Alta(codigo);
            sinNorma["norma"] = norma;
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/planillas/conceptos", sinNorma)).StatusCode);
        }
        foreach (var (campo, valor) in new (string, object?)[] { ("naturaleza", "Bono"), ("naturaleza", null), ("codigo", "minusculas"),
                     ("nombre", " "), ("orden", null), ("vigenteDesde", null), ("vigenteHasta", "2039-01-01"), ("tipoCalculo", null) })
        {
            var malo = Alta(codigo);
            malo[campo] = valor;
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/planillas/conceptos", malo)).StatusCode);
        }
        Assert.DoesNotContain(await Listar(c), x => x.Codigo == codigo);

        // Completo: version 1 Propuesta con los efectos tal como se enviaron (false explicito se respeta).
        var alta = Alta(codigo);
        alta["naturaleza"] = "CargaPatronal";
        var creado = await Crear(c, alta);
        var v1 = Assert.Single(creado.Versiones);
        Assert.Equal((codigo, "CargaPatronal", 1, "Propuesto", propone), (creado.Codigo, creado.Naturaleza, v1.Version, v1.Estado, v1.PropuestoPor));
        Assert.Equal((true, true, true, false, false), (v1.Cotiza, v1.GravaRenta, v1.SumaAguinaldo, v1.SumaSalarioEscolar, v1.PermiteSalarioGlobal));
        Assert.Equal(("MontoMensual", 10, "Ley de Salarios de la Administracion Publica art. 1"), (v1.TipoCalculo, v1.Orden, v1.Norma));
        Assert.Null(creado.Vigente); // propuesta: aun no rige

        // Bitacora: ids y codigos, nunca otros datos.
        await using var db = d.Admin();
        var b = await db.Bitacora.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Entidad == "concepto" && x.EntidadId == creado.Id.ToString()).ToListAsync();
        Assert.Equal("concepto_propuesto", Assert.Single(b).Accion);
        Assert.DoesNotContain("Ley de Salarios", b[0].ValorAnterior ?? "");
    }

    [Fact]
    public async Task Cambiar_un_efecto_crea_version_2_y_conserva_la_1()
    {
        var (d, inst, c, rev, _) = await Escenario("con-v2");
        var creado = await Crear(c, Alta(Codigo("VDS"), "2040-01-01"));
        var v1 = creado.Versiones.Single();
        await Aprobar(rev, v1.Id);

        var v2 = await NuevaVersion(c, creado.Id, Version("2041-01-01", cotiza: false));
        Assert.Equal((2, "Propuesto", false), (v2.Version, v2.Estado, v2.Cotiza));
        // Propuesta: la 1 sigue abierta y sin cambios.
        var antes = await Obtener(c, creado.Id);
        Assert.Equal(((DateOnly?)null, true), (antes.Versiones.Single(x => x.Version == 1).VigenteHasta, antes.Versiones.Single(x => x.Version == 1).Cotiza));

        await Aprobar(rev, v2.Id);
        var despues = await Obtener(c, creado.Id);
        Assert.Equal(2, despues.Versiones.Count);
        var c1 = despues.Versiones.Single(x => x.Version == 1);
        var c2 = despues.Versiones.Single(x => x.Version == 2);
        Assert.Equal(("Aprobado", true, (DateOnly?)new DateOnly(2041, 1, 1), "Ley de Salarios de la Administracion Publica art. 1"),
            (c1.Estado, c1.Cotiza, c1.VigenteHasta, c1.Norma));
        Assert.Equal(("Aprobado", false, (DateOnly?)null, "Reforma art. 2"), (c2.Estado, c2.Cotiza, c2.VigenteHasta, c2.Norma));

        // La version aprobada es inmutable en la BD salvo cerrar su vigencia.
        await using (var cn = await ConexionApp(inst))
        await using (var cmd = new NpgsqlCommand("UPDATE planilla.concepto_version SET cotiza = NOT cotiza WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", v2.Id);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }

        // Una version cuya vigencia se traslapa con una aprobada no se aprueba (409, nada cambia).
        var v3 = await NuevaVersion(c, creado.Id, Version("2040-06-01"));
        Assert.Equal(HttpStatusCode.Conflict, (await rev.PostAsync($"/planillas/conceptos/versiones/{v3.Id}/aprobar", null)).StatusCode);
        Assert.Equal("Propuesto", (await Obtener(c, creado.Id)).Versiones.Single(x => x.Id == v3.Id).Estado);

        await using var db = d.Admin();
        var acciones = await db.Bitacora.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Entidad == "concepto_version" && x.EntidadId == v2.Id.ToString())
            .Select(x => x.Accion).ToListAsync();
        Assert.Equal(new[] { "concepto_version_aprobada", "concepto_version_propuesta" }, acciones.Order());
    }

    [Fact]
    public async Task Version_vigente_depende_de_la_fecha()
    {
        // Dominio: [desde, hasta), solo aprobadas.
        ConceptoVersion V(int n, DateOnly desde, DateOnly? hasta, EstadoPropuesta e) =>
            new() { Version = n, VigenteDesde = desde, VigenteHasta = hasta, Estado = e };
        var versiones = new[]
        {
            V(1, new(2040, 1, 1), new(2041, 1, 1), EstadoPropuesta.Aprobado),
            V(2, new(2041, 1, 1), null, EstadoPropuesta.Aprobado),
            V(3, new(2042, 1, 1), null, EstadoPropuesta.Propuesto),
        };
        Assert.Null(ConceptoVersion.VigenteEn(versiones, new DateOnly(2039, 12, 31)));
        Assert.Equal(1, ConceptoVersion.VigenteEn(versiones, new DateOnly(2040, 12, 31))!.Version);
        Assert.Equal(2, ConceptoVersion.VigenteEn(versiones, new DateOnly(2041, 1, 1))!.Version);
        Assert.Equal(2, ConceptoVersion.VigenteEn(versiones, new DateOnly(2042, 6, 1))!.Version); // la 3 esta propuesta

        // API: ?fecha= elige la version vigente.
        var (_, _, c, rev, _) = await Escenario("con-vig");
        var creado = await Crear(c, Alta(Codigo("VIG"), "2040-01-01"));
        await Aprobar(rev, creado.Versiones.Single().Id);
        var v2 = await NuevaVersion(c, creado.Id, Version("2041-01-01", cotiza: false));
        await Aprobar(rev, v2.Id);

        Assert.Null((await Obtener(c, creado.Id, "2039-12-31")).Vigente);
        Assert.Equal((1, true), ((await Obtener(c, creado.Id, "2040-06-01")).Vigente!.Version, (await Obtener(c, creado.Id, "2040-06-01")).Vigente!.Cotiza));
        Assert.Equal(1, (await Obtener(c, creado.Id, "2040-12-31")).Vigente!.Version);
        Assert.Equal((2, false), ((await Obtener(c, creado.Id, "2041-01-01")).Vigente!.Version, (await Obtener(c, creado.Id, "2041-01-01")).Vigente!.Cotiza));
    }

    [Fact]
    public async Task Solo_una_version_propuesta_a_la_vez()
    {
        var (_, inst, c, rev, propone) = await Escenario("con-una");
        var creado = await Crear(c, Alta(Codigo("UNA")));
        // La version 1 esta propuesta: no se propone otra.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/planillas/conceptos/{creado.Id}/versiones", Version("2041-01-01"))).StatusCode);

        await Aprobar(rev, creado.Versiones.Single().Id);
        var v2 = await NuevaVersion(c, creado.Id, Version("2041-01-01"));
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/planillas/conceptos/{creado.Id}/versiones", Version("2042-01-01"))).StatusCode);

        // La BD tambien lo impide (indice unico parcial), aunque se salte la aplicacion.
        await using (var cn = await ConexionApp(inst))
        await using (var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.concepto_version (institucion_id, concepto_id, version, cotiza, grava_renta, suma_aguinaldo,
                suma_salario_escolar, permite_salario_global, tipo_calculo, orden, norma, vigente_desde, estado, propuesto_por, propuesto_en)
              VALUES (@i, @c, 99, true, true, true, true, false, 'MontoMensual', 1, 'n', '2050-01-01', 'Propuesto', @p, now())", cn))
        {
            cmd.Parameters.AddWithValue("i", inst);
            cmd.Parameters.AddWithValue("c", creado.Id);
            cmd.Parameters.AddWithValue("p", propone);
            Assert.Equal("23505", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }

        // Rechazada la 2 (definitiva), se puede proponer la 3.
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync($"/planillas/conceptos/versiones/{v2.Id}/rechazar", null)).StatusCode);
        var v3 = await NuevaVersion(c, creado.Id, Version("2042-01-01"));
        Assert.Equal(3, v3.Version);
        await using (var cn = await ConexionApp(inst))
        await using (var cmd = new NpgsqlCommand("UPDATE planilla.concepto_version SET estado = 'Propuesto', resuelto_por = NULL, resuelto_en = NULL WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", v2.Id);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        Assert.Equal(new[] { "Aprobado", "Rechazado", "Propuesto" },
            (await Obtener(c, creado.Id)).Versiones.OrderBy(x => x.Version).Select(x => x.Estado));
    }

    [Fact]
    public async Task Quien_propone_la_version_no_la_aprueba()
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "con-dos");
        var proponeId = await d.UsuarioPlanilla(inst, "prop@con-dos.test", "ver", "configurar", "revisar");
        var propone = d.Cliente(proponeId, inst);
        var revisaId = await d.UsuarioPlanilla(inst, "rev@con-dos.test", "ver", "revisar");
        var revisa = d.Cliente(revisaId, inst);
        var soloVer = d.Cliente(await d.UsuarioPlanilla(inst, "ver@con-dos.test", "ver"), inst);
        var admin = d.Cliente(await d.Usuario(inst, "adm@con-dos.test", admin: true), inst);

        // Permisos: proponer exige configurar; resolver exige revisar; admin sin bypass.
        Assert.Equal(HttpStatusCode.OK, (await soloVer.GetAsync("/planillas/conceptos")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.PostAsJsonAsync("/planillas/conceptos", Alta(Codigo("DOS")))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await revisa.PostAsJsonAsync("/planillas/conceptos", Alta(Codigo("DOS")))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/planillas/conceptos", Alta(Codigo("DOS")))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/planillas/conceptos")).StatusCode);

        var creado = await Crear(propone, Alta(Codigo("DOS")));
        var v1 = creado.Versiones.Single();
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.PostAsync($"/planillas/conceptos/versiones/{v1.Id}/aprobar", null)).StatusCode);
        // Quien propone no resuelve, aunque tenga planilla.revisar.
        Assert.Equal(HttpStatusCode.Forbidden, (await propone.PostAsync($"/planillas/conceptos/versiones/{v1.Id}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await propone.PostAsync($"/planillas/conceptos/versiones/{v1.Id}/rechazar", null)).StatusCode);
        // Y la BD lo impide aunque se salte la aplicacion.
        await using (var cn = await ConexionApp(inst))
        await using (var cmd = new NpgsqlCommand(
            "UPDATE planilla.concepto_version SET estado = 'Aprobado', resuelto_por = propuesto_por, resuelto_en = now() WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", v1.Id);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }

        await Aprobar(revisa, v1.Id);
        var a = (await Obtener(propone, creado.Id)).Versiones.Single();
        Assert.Equal(("Aprobado", (long?)revisaId), (a.Estado, a.ResueltoPor));
        Assert.Equal(HttpStatusCode.Conflict, (await revisa.PostAsync($"/planillas/conceptos/versiones/{v1.Id}/rechazar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await revisa.PostAsync($"/planillas/conceptos/versiones/{v1.Id}/aprobar", null)).StatusCode);
    }

    [Fact]
    public async Task Parametro_inexistente_se_rechaza()
    {
        var (d, _, c, rev, _) = await Escenario("con-par");
        var otra = await InstitucionActiva(d, "con-par-otra");
        var nacional = Codigo("NAC");
        var propio = Codigo("PRO");
        var ajeno = Codigo("AJE");

        // Nacional (lo propone la plataforma; basta que exista no rechazado).
        var r = await Plataforma(PlataformaPropone).PostAsJsonAsync("/plataforma/planillas/parametros",
            new { codigo = nacional, tipo = "Tasa", valor = new { tasa = "0.105" }, vigenteDesde = "2040-01-01", norma = "Decreto" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        // Excepcion propia de esta institucion y otra de la institucion ajena.
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/planillas/parametros",
            new { codigo = propio, tipo = "Monto", valor = new { monto = "1.00" }, vigenteDesde = "2040-01-01", norma = "Convencion" })).StatusCode);
        var cOtra = d.Cliente(await d.UsuarioPlanilla(otra, "prop@con-par-otra.test", "ver", "configurar"), otra);
        Assert.Equal(HttpStatusCode.Created, (await cOtra.PostAsJsonAsync("/planillas/parametros",
            new { codigo = ajeno, tipo = "Monto", valor = new { monto = "1.00" }, vigenteDesde = "2040-01-01", norma = "Convencion" })).StatusCode);

        foreach (var inexistente in new[] { Codigo("NOEXISTE"), ajeno })
        {
            var malo = Alta(Codigo("PAR"));
            malo["tipoCalculo"] = "Porcentaje";
            malo["parametroCodigo"] = inexistente;
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/planillas/conceptos", malo)).StatusCode);
        }

        var conNacional = Alta(Codigo("PAR"));
        conNacional["tipoCalculo"] = "Porcentaje";
        conNacional["parametroCodigo"] = nacional;
        Assert.Equal(nacional, (await Crear(c, conNacional)).Versiones.Single().ParametroCodigo);
        var conPropio = Alta(Codigo("PAR"));
        conPropio["parametroCodigo"] = propio;
        var creado = await Crear(c, conPropio);
        Assert.Equal(propio, creado.Versiones.Single().ParametroCodigo);

        // Tambien al proponer una version nueva.
        await Aprobar(rev, creado.Versiones.Single().Id);
        var nueva = Version("2041-01-01");
        nueva["parametroCodigo"] = Codigo("NOEXISTE");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/planillas/conceptos/{creado.Id}/versiones", nueva)).StatusCode);
    }

    [Fact]
    public async Task Tipo_formula_responde_400_hasta_el_Inc_30()
    {
        var (_, _, c, rev, _) = await Escenario("con-for");
        var codigo = Codigo("FOR");
        var formula = Alta(codigo);
        formula["tipoCalculo"] = "Formula";
        var r = await c.PostAsJsonAsync("/planillas/conceptos", formula);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("tipoCalculo", await r.Content.ReadAsStringAsync());
        Assert.DoesNotContain(await Listar(c), x => x.Codigo == codigo);

        var creado = await Crear(c, Alta(codigo));
        await Aprobar(rev, creado.Versiones.Single().Id);
        var v = Version("2041-01-01");
        v["tipoCalculo"] = "Formula";
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/planillas/conceptos/{creado.Id}/versiones", v)).StatusCode);
        Assert.Single((await Obtener(c, creado.Id)).Versiones);
    }

    [Fact]
    public async Task Codigo_unico_por_institucion_y_repetible_entre_instituciones()
    {
        var (d, inst, c, _, _) = await Escenario("con-cod-a");
        var otra = await InstitucionActiva(d, "con-cod-b");
        var cOtra = d.Cliente(await d.UsuarioPlanilla(otra, "prop@con-cod-b.test", "ver", "configurar"), otra);
        var codigo = Codigo("COD");

        var a = await Crear(c, Alta(codigo));
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/planillas/conceptos", Alta(codigo))).StatusCode);
        var b = await Crear(cOtra, Alta(codigo));
        Assert.NotEqual(a.Id, b.Id);

        // Aislamiento: cada una ve solo el suyo; el id ajeno es 404 en lectura, version nueva y resolucion.
        Assert.Equal(a.Id, (await Listar(c)).Single(x => x.Codigo == codigo).Id);
        Assert.Equal(b.Id, (await Listar(cOtra)).Single(x => x.Codigo == codigo).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await cOtra.GetAsync($"/planillas/conceptos/{a.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cOtra.PostAsJsonAsync($"/planillas/conceptos/{a.Id}/versiones", Version("2041-01-01"))).StatusCode);
        var revOtra = d.Cliente(await d.UsuarioPlanilla(otra, "rev@con-cod-b.test", "ver", "revisar"), otra);
        Assert.Equal(HttpStatusCode.NotFound, (await revOtra.PostAsync($"/planillas/conceptos/versiones/{a.Versiones.Single().Id}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await revOtra.PostAsync($"/planillas/conceptos/versiones/{a.Versiones.Single().Id}/rechazar", null)).StatusCode);
        Assert.Equal("Propuesto", (await Obtener(c, a.Id)).Versiones.Single().Estado);

        // La BD: unico por institucion y la version no puede colgar de un concepto de otra institucion (FK compuesta).
        await using var cn = await ConexionApp(inst);
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, creado_por, creado_en) VALUES (@i, @c, 'x', 'Pago', 1, now())", cn))
        {
            cmd.Parameters.AddWithValue("i", inst);
            cmd.Parameters.AddWithValue("c", codigo);
            Assert.Equal("23505", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
    }

    [Fact]
    public async Task Pendientes_lista_conceptos_sin_aprobar()
    {
        var (_, _, c, rev, _) = await Escenario("con-pend");
        var sinAprobar = await Crear(c, Alta(Codigo("PSA")));
        var aprobado = await Crear(c, Alta(Codigo("PAP")));
        await Aprobar(rev, aprobado.Versiones.Single().Id);

        async Task<List<PendienteDto>> Pendientes() =>
            (await c.GetFromJsonAsync<List<PendienteDto>>("/planillas/configuracion/pendientes"))!;

        var p = await Pendientes();
        Assert.Contains(p, x => x.Codigo == "concepto" && x.Referencia == sinAprobar.Codigo && !string.IsNullOrWhiteSpace(x.Mensaje));
        Assert.DoesNotContain(p, x => x.Referencia == aprobado.Codigo);

        // Una version nueva propuesta de un concepto aprobado lo vuelve a listar hasta resolverla.
        var v2 = await NuevaVersion(c, aprobado.Id, Version("2041-01-01"));
        Assert.Contains(await Pendientes(), x => x.Codigo == "concepto" && x.Referencia == aprobado.Codigo);
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync($"/planillas/conceptos/versiones/{v2.Id}/rechazar", null)).StatusCode);
        Assert.DoesNotContain(await Pendientes(), x => x.Referencia == aprobado.Codigo);

        await Aprobar(rev, sinAprobar.Versiones.Single().Id);
        Assert.DoesNotContain(await Pendientes(), x => x.Codigo == "concepto");
    }
}
