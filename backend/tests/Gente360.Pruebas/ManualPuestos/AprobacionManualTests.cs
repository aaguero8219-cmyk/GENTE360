using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Infraestructura.ManualPuestos;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>Aprobacion step-up del Manual de Puestos: bandeja, aprobar/rechazar/devolver e historial inmutable (RQ 08-09 / 08-08).</summary>
public class AprobacionManualTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 6, 15);

    private sealed record Mundo(DatosTenant D, long Inst, long Clase, long Vigente, long Pendiente, long UsuarioRedactor,
        long PersonaAprobadora, long UsuarioAprobador, HttpClient Aprobador, HttpClient Redactor, HttpClient Admin);

    private static async Task<long> Persona(DatosTenant d, long inst, string cedula)
    {
        await using var db = d.Admin();
        var p = new Persona { InstitucionId = inst, NumeroIdentificacion = cedula, Nombre = cedula, PrimerApellido = "X", Estado = EstadoPersona.Activo, FechaIngreso = Hoy, FechaBaseAntiguedad = Hoy };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static DescripcionPuesto Desc(long inst, long clase, int version, EstadoDescripcionPuesto estado, long grado, long creador, string proposito) => new()
    {
        InstitucionId = inst, ClasePuestoId = clase, Version = version, Estado = estado, CodigoClase = "c", Proposito = proposito,
        ResultadosEsperados = "r", ImpactoGestion = "i", RelacionesTrabajo = "rt", ActivosEquipoMateriales = "a", IndependenciaFuncional = "if",
        MedioAmbiente = "m", PersonalACargo = "pc", CatalogoGradoAcademicoId = grado, Categoria = "Profesional", PolizaFidelidad = false,
        CreadoPor = creador, FechaCreacion = DateTimeOffset.UtcNow,
    };

    /// <param name="conVigente">true: v1 Vigente + v2 Pendiente (cambia proposito y un item). false: solo v1 Pendiente (primera version).</param>
    private async Task<Mundo> Armar(string codigo, bool conVigente = true, bool redactorEsAprobador = false)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var pApr = await Persona(d, inst, codigo + "-a");
        var pRed = redactorEsAprobador ? pApr : await Persona(d, inst, codigo + "-r");
        var uApr = await d.UsuarioPoblacion(inst, $"a@{codigo}.test", pApr, ("manual-puestos", "aprobar"));
        var uRed = await d.UsuarioPoblacion(inst, $"r@{codigo}.test", pRed, ("manual-puestos", "gestionar"), ("manual-puestos", "aprobar"));
        var uAdm = await d.Usuario(inst, $"adm@{codigo}.test", admin: true);
        long clase, grado, vig = 0, pend;
        await using (var db = d.Admin())
        {
            db.ParametrosManualPuestos.Add(new ParametrosManualPuestos { InstitucionId = inst, PersonaAprobadoraId = pApr });
            var c = new ClasePuesto { InstitucionId = inst, Codigo = "c", Nombre = "Profesional 1" };
            var g = new CatalogoGradoAcademico { InstitucionId = inst, Nombre = "Lic", TipoCategoria = TipoCategoriaGrado.Profesional };
            db.ClasesPuesto.Add(c); db.CatalogoGradosAcademicos.Add(g);
            await db.SaveChangesAsync();
            clase = c.Id; grado = g.Id;
            if (conVigente)
            {
                var v = Desc(inst, clase, 1, EstadoDescripcionPuesto.Vigente, grado, uRed, "Proposito viejo");
                db.DescripcionesPuesto.Add(v);
                await db.SaveChangesAsync();
                vig = v.Id;
                db.ItemsDescripcionPuesto.Add(new ItemDescripcionPuesto { InstitucionId = inst, DescripcionPuestoId = v.Id, Tipo = TipoItemDescripcion.Experiencia, Orden = 1, Texto = "1 a\u00f1o" });
            }
            var p = Desc(inst, clase, conVigente ? 2 : 1, EstadoDescripcionPuesto.Pendiente, grado, uRed, conVigente ? "Proposito nuevo" : "Proposito viejo");
            db.DescripcionesPuesto.Add(p);
            await db.SaveChangesAsync();
            pend = p.Id;
            db.ItemsDescripcionPuesto.Add(new ItemDescripcionPuesto { InstitucionId = inst, DescripcionPuestoId = p.Id, Tipo = TipoItemDescripcion.Experiencia, Orden = 1, Texto = conVigente ? "3 a\u00f1os" : "1 a\u00f1o" });
            await db.SaveChangesAsync();
        }
        return new Mundo(d, inst, clase, vig, pend, uRed, pApr, uApr, d.Cliente(uApr, inst), d.Cliente(uRed, inst), d.Cliente(uAdm, inst));
    }

    private static string Url(long id, string accion = "") => $"/manual-puestos/aprobacion/{id}{accion}";

    private static async Task<EstadoDescripcionPuesto> Estado(Mundo m, long id)
    {
        await using var db = m.D.Admin();
        return (await db.DescripcionesPuesto.SingleAsync(x => x.Id == id)).Estado;
    }

    [Fact]
    public async Task Aprobar_con_stepup_pasa_a_Vigente_inhabilita_la_anterior_y_consolida_historial_con_solo_lo_modificado()
    {
        var m = await Armar("am-ok");
        var r = await m.Aprobador.PostAprobarAsync(Url(m.Pendiente, "/aprobar"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Pendiente));
        Assert.Equal(EstadoDescripcionPuesto.Inhabilitada, await Estado(m, m.Vigente));
        await using var db = m.D.Admin();
        var n = await db.DescripcionesPuesto.SingleAsync(x => x.Id == m.Pendiente);
        Assert.Equal(m.UsuarioAprobador, n.AprobadoPor);
        Assert.NotNull(n.FechaAprobacion);
        var h = await db.HistorialesManualPuesto.Include(x => x.Cambios).SingleAsync(x => x.DescripcionPuestoId == m.Pendiente);
        Assert.Equal(2, h.Numero);
        Assert.Equal(m.Clase, h.ClasePuestoId);
        Assert.Equal(m.UsuarioAprobador, h.UsuarioId);
        Assert.Equal(new[] { "Items.Experiencia", "Proposito" }, h.Cambios.Select(c => c.Campo).Order().ToArray());
        var prop = h.Cambios.Single(c => c.Campo == "Proposito");
        Assert.Equal("Proposito viejo", prop.ValorAnterior);
        Assert.Equal("Proposito nuevo", prop.ValorNuevo);
        Assert.Equal(1, await db.Bitacora.CountAsync(b => b.InstitucionId == m.Inst && b.Accion == "manual_puesto_aprobado"));
        Assert.Equal(1, await db.Bitacora.CountAsync(b => b.InstitucionId == m.Inst && b.Accion == "stepup_confirmado" && b.Entidad == "manual_puesto"));
    }

    [Fact]
    public async Task Primera_version_consolida_todos_los_campos_con_valor_anterior_nulo()
    {
        var m = await Armar("am-prim", conVigente: false);
        var r = await m.Aprobador.PostAprobarAsync(Url(m.Pendiente, "/aprobar"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = m.D.Admin();
        var h = await db.HistorialesManualPuesto.Include(x => x.Cambios).SingleAsync(x => x.DescripcionPuestoId == m.Pendiente);
        Assert.Contains(h.Cambios, c => c.Campo == "Proposito" && c.ValorAnterior is null && c.ValorNuevo == "Proposito viejo");
        Assert.All(h.Cambios, c => Assert.Null(c.ValorAnterior));
        Assert.DoesNotContain(h.Cambios, c => c.ValorNuevo is null);
    }

    [Fact]
    public async Task Aprobar_sin_stepup_o_con_clave_erronea_es_400_y_no_cambia_nada()
    {
        var m = await Armar("am-su");
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Aprobador.PostAsync(Url(m.Pendiente, "/aprobar"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Aprobador.PostAprobarAsync(Url(m.Pendiente, "/aprobar"), "clave-mala")).StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));
        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Vigente));
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.HistorialesManualPuesto.CountAsync(x => x.InstitucionId == m.Inst));
    }

    [Fact]
    public async Task Separacion_de_deberes_el_redactor_no_se_autoaprueba_pero_el_admin_si_puede()
    {
        var m = await Armar("am-sod");
        // El redactor tiene el permiso pero no es el aprobador efectivo: 403.
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Redactor.PostAprobarAsync(Url(m.Pendiente, "/aprobar"))).StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));
        // Admin (bypass).
        Assert.Equal(HttpStatusCode.OK, (await m.Admin.PostAprobarAsync(Url(m.Pendiente, "/aprobar"))).StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Pendiente));
    }

    [Fact]
    public async Task Si_el_redactor_es_el_aprobador_configurado_no_puede_aprobar_su_propia_version()
    {
        var m = await Armar("am-sod2", redactorEsAprobador: true);
        // El configurado es el redactor y no hay jefatura: sin aprobador efectivo -> nadie no-admin aprueba.
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Redactor.PostAprobarAsync(Url(m.Pendiente, "/aprobar"))).StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));
    }

    [Fact]
    public async Task Sin_permiso_aprobar_403_e_id_inexistente_404()
    {
        var m = await Armar("am-perm");
        var u = await m.D.Usuario(m.Inst, "x@am-perm.test", permisos: ("manual-puestos", "gestionar"));
        Assert.Equal(HttpStatusCode.Forbidden, (await m.D.Cliente(u, m.Inst).PostAprobarAsync(Url(m.Pendiente, "/aprobar"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Aprobador.PostAprobarAsync(Url(99999999, "/aprobar"))).StatusCode);
    }

    [Theory]
    [InlineData(EstadoDescripcionPuesto.Rechazado)]
    [InlineData(EstadoDescripcionPuesto.Devuelto)]
    [InlineData(EstadoDescripcionPuesto.Borrador)]
    [InlineData(EstadoDescripcionPuesto.EnFirma)]
    [InlineData(EstadoDescripcionPuesto.Vigente)]
    public async Task Acciones_desde_un_estado_distinto_de_Pendiente_dan_409(EstadoDescripcionPuesto estado)
    {
        var m = await Armar("am-st-" + estado.ToString().ToLowerInvariant());
        // Vigente: se actua sobre la Vigente existente; los demas estados se fuerzan sobre la version Pendiente.
        var objetivo = estado == EstadoDescripcionPuesto.Vigente ? m.Vigente : m.Pendiente;
        if (estado != EstadoDescripcionPuesto.Vigente) await Cambiar(m, m.Pendiente, estado);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Aprobador.PostAprobarAsync(Url(objetivo, "/aprobar"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Aprobador.PostAsJsonAsync(Url(objetivo, "/rechazar"), new { justificacion = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Aprobador.PostAsJsonAsync(Url(objetivo, "/devolver"), new { justificacion = "x" })).StatusCode);
    }

    private static async Task Cambiar(Mundo m, long id, EstadoDescripcionPuesto e)
    {
        await using var db = m.D.Admin();
        await db.DescripcionesPuesto.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, e));
    }

    [Fact]
    public async Task Rechazar_exige_justificacion_la_guarda_en_bitacora_y_no_toca_la_Vigente()
    {
        var m = await Armar("am-rech");
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Aprobador.PostAsJsonAsync(Url(m.Pendiente, "/rechazar"), new { justificacion = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Aprobador.PostAsJsonAsync(Url(m.Pendiente, "/rechazar"), new { justificacion = new string('x', 1001) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Aprobador.PostAsync(Url(m.Pendiente, "/rechazar"), null)).StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));

        var r = await m.Aprobador.PostAsJsonAsync(Url(m.Pendiente, "/rechazar"), new { justificacion = "No cumple el formato" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Rechazado, await Estado(m, m.Pendiente));
        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Vigente));
        await using var db = m.D.Admin();
        var b = await db.Bitacora.SingleAsync(x => x.InstitucionId == m.Inst && x.Accion == "manual_puesto_rechazado");
        Assert.Contains("No cumple el formato", b.ValorAnterior);
        Assert.Equal(0, await db.HistorialesManualPuesto.CountAsync(x => x.InstitucionId == m.Inst));
        // No es el aprobador efectivo -> 403.
        var m2 = await Armar("am-rech2");
        Assert.Equal(HttpStatusCode.Forbidden, (await m2.Redactor.PostAsJsonAsync(Url(m2.Pendiente, "/rechazar"), new { justificacion = "x" })).StatusCode);
    }

    [Fact]
    public async Task Devolver_exige_justificacion_deja_Devuelto_y_es_editable_por_PUT()
    {
        var m = await Armar("am-dev");
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Aprobador.PostAsJsonAsync(Url(m.Pendiente, "/devolver"), new { justificacion = "" })).StatusCode);
        var r = await m.Aprobador.PostAsJsonAsync(Url(m.Pendiente, "/devolver"), new { justificacion = "Falta detallar competencias" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Devuelto, await Estado(m, m.Pendiente));
        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Vigente));
        await using (var db = m.D.Admin())
        {
            var b = await db.Bitacora.SingleAsync(x => x.InstitucionId == m.Inst && x.Accion == "manual_puesto_devuelto");
            Assert.Contains("Falta detallar competencias", b.ValorAnterior);
        }
        var grado = await GradoId(m);
        var put = await m.Redactor.PutAsJsonAsync($"/manual-puestos/clases/{m.Clase}/descripcion", new
        {
            proposito = "Corregido", resultadosEsperados = "R", impactoGestion = "I", relacionesTrabajo = "R", activosEquipoMateriales = "A",
            independenciaFuncional = "I", medioAmbiente = "M", personalACargo = "N", polizaFidelidad = false, catalogoGradoAcademicoId = grado,
            items = Array.Empty<object>(),
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
    }

    private static async Task<long> GradoId(Mundo m)
    {
        await using var db = m.D.Admin();
        return await db.CatalogoGradosAcademicos.Where(g => g.InstitucionId == m.Inst).Select(g => g.Id).FirstAsync();
    }

    [Fact]
    public async Task Bandeja_lista_pendientes_al_aprobador_y_aisla_por_institucion()
    {
        var m = await Armar("am-ban");
        var otro = await Armar("am-ban2");
        var j = await m.Aprobador.GetFromJsonAsync<JsonElement>("/manual-puestos/aprobacion");
        var items = j.GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(m.Pendiente, items[0].GetProperty("id").GetInt64());
        Assert.Equal("Profesional 1", items[0].GetProperty("nombreCargo").GetString());
        Assert.Equal("Pendiente", items[0].GetProperty("estado").GetString());
        Assert.False(string.IsNullOrEmpty(items[0].GetProperty("consecutivo").GetString()));
        // El redactor (no es el aprobador efectivo) no ve la version en su bandeja; el admin si.
        Assert.Equal(0, (await m.Redactor.GetFromJsonAsync<JsonElement>("/manual-puestos/aprobacion")).GetProperty("items").GetArrayLength());
        Assert.Equal(1, (await m.Admin.GetFromJsonAsync<JsonElement>("/manual-puestos/aprobacion")).GetProperty("items").GetArrayLength());
        // RLS: el aprobador de otra institucion no puede actuar sobre esta version (404, no 403 ni 200).
        Assert.Equal(HttpStatusCode.NotFound, (await otro.Aprobador.PostAprobarAsync(Url(m.Pendiente, "/aprobar"))).StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));
    }

    [Fact]
    public async Task Historial_es_inmutable_el_rol_de_la_app_no_puede_actualizar_ni_borrar()
    {
        var m = await Armar("am-inm");
        Assert.Equal(HttpStatusCode.OK, (await m.Aprobador.PostAprobarAsync(Url(m.Pendiente, "/aprobar"))).StatusCode);
        await using var cx = new NpgsqlConnection(pg.CadenaApp);
        await cx.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE historial_manual_puesto SET numero = 99",
            "DELETE FROM historial_manual_puesto",
            "UPDATE cambio_historial_manual_puesto SET valor_nuevo = 'x'",
            "DELETE FROM cambio_historial_manual_puesto",
        })
        {
            await using var cmd = new NpgsqlCommand(sql, cx);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
        }
    }

    [Fact]
    public void Calculador_detecta_solo_los_campos_cambiados()
    {
        var a = Desc(1, 1, 1, EstadoDescripcionPuesto.Vigente, 1, 1, "A");
        var n = Desc(1, 1, 2, EstadoDescripcionPuesto.Pendiente, 1, 1, "A");
        Assert.Empty(CalculadorDiffManual.Calcular(a, [], n, []));
        n.Observacion = "obs";
        var c = Assert.Single(CalculadorDiffManual.Calcular(a, [], n, []));
        Assert.Equal(("Observacion", (string?)null, "obs"), (c.Campo, c.ValorAnterior, c.ValorNuevo));
    }
}
