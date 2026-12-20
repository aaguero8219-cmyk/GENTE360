using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Aprobacion de horas extra (Task 5): bandeja por nivel, avance de cadena, separacion de deberes y cancelacion.</summary>
public class HorasExtraAprobacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record SolDto(long Id, string Estado, int NivelActual, string? Justificacion);
    private record PasoDto(int Orden, long AprobadorPersonaId, string Estado, string? Motivo);
    private record DetalleDto(SolDto Solicitud, List<PasoDto> Cadena);
    private record ItemBandeja(long Id, int NivelActual);
    private record BandejaResp(List<ItemBandeja> Items, int Total);

    private sealed record Mundo(DatosTenant D, long Inst, long Beneficiado, long Jefe, long Rh, long Autorizador, long Ajeno,
        HttpClient CJefe, HttpClient CRh, HttpClient CAut, HttpClient CAjeno, HttpClient CAdmin, long AdminUsuario);

    private static async Task<long> Persona(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "hea-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<Mundo> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var ben = await Persona(d, inst, "ben");
        var jefe = await Persona(d, inst, "jefe");
        var rh = await Persona(d, inst, "rh");
        var aut = await Persona(d, inst, "aut");
        var ajeno = await Persona(d, inst, "ajeno");
        var cJefe = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", jefe), inst);
        var cRh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@" + codigo + ".test", rh), inst);
        var cAut = d.Cliente(await d.UsuarioPoblacion(inst, "aut@" + codigo + ".test", aut), inst);
        var cAjeno = d.Cliente(await d.UsuarioPoblacion(inst, "ajeno@" + codigo + ".test", ajeno), inst);
        var uAdmin = await d.Usuario(inst, "adm@" + codigo + ".test", admin: true);
        return new Mundo(d, inst, ben, jefe, rh, aut, ajeno, cJefe, cRh, cAut, cAjeno, d.Cliente(uAdmin, inst), uAdmin);
    }

    /// <summary>Solicitud EnAprobacion (nivel 1) con cadena de 2 niveles: Orden 1 = RH, Orden 2 = autorizador. Proponente = jefe.</summary>
    private static async Task<long> Solicitud(Mundo m)
    {
        await using var db = m.D.Admin();
        var s = new SolicitudHoraExtra
        {
            InstitucionId = m.Inst, PersonaId = m.Beneficiado, ProponentePersonaId = m.Jefe, Justificacion = "Cierre",
            Estado = EstadoSolicitudHoraExtra.EnAprobacion, NivelActual = 1, TotalHoras = 2m, CostoEstimadoTotal = 12000m,
            SalarioBaseSnapshot = 960000m, DivisorSnapshot = 240, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesHoraExtra.Add(s);
        await db.SaveChangesAsync();
        db.AprobacionesHoraExtra.AddRange(
            new AprobacionHoraExtra { InstitucionId = m.Inst, SolicitudId = s.Id, Orden = 1, AprobadorPersonaId = m.Rh, Estado = EstadoPasoAprobacionHE.Pendiente },
            new AprobacionHoraExtra { InstitucionId = m.Inst, SolicitudId = s.Id, Orden = 2, AprobadorPersonaId = m.Autorizador, Estado = EstadoPasoAprobacionHE.Pendiente });
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task<List<long>> Bandeja(HttpClient c)
    {
        var r = await c.GetAsync("/horas-extra/bandeja");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<BandejaResp>())!.Items.Select(i => i.Id).ToList();
    }

    private static async Task<DetalleDto> Detalle(HttpClient c, long id)
    {
        var r = await c.GetAsync($"/horas-extra/{id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<DetalleDto>())!;
    }

    private static Task<HttpResponseMessage> Aprobar(HttpClient c, long id) => c.PostAprobarAsync($"/horas-extra/{id}/aprobar");
    private static Task<HttpResponseMessage> Rechazar(HttpClient c, long id, string? motivo) =>
        c.PostAsJsonAsync($"/horas-extra/{id}/rechazar", new { motivo });

    [Fact]
    public async Task Bandeja_muestra_solo_al_aprobador_del_nivel_actual()
    {
        var m = await Preparar("hea-band");
        var id = await Solicitud(m);

        Assert.Contains(id, await Bandeja(m.CRh));
        Assert.DoesNotContain(id, await Bandeja(m.CAut));   // nivel 2 todavia no
        Assert.Empty(await Bandeja(m.CAjeno));
        Assert.Empty(await Bandeja(m.CJefe));
    }

    [Fact]
    public async Task El_proponente_no_puede_aprobar_ni_rechazar_403()
    {
        var m = await Preparar("hea-sod");
        var id = await Solicitud(m);

        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m.CJefe, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Rechazar(m.CJefe, id, "no")).StatusCode);
        Assert.Equal("EnAprobacion", (await Detalle(m.CAdmin, id)).Solicitud.Estado);
    }

    [Fact]
    public async Task Repositorio_proponente_en_la_cadena_es_NoEsAprobador()
    {
        var m = await Preparar("hea-sodrepo");
        var id = await Solicitud(m);
        await using (var db = m.D.Admin())
            await db.AprobacionesHoraExtra.Where(a => a.SolicitudId == id && a.Orden == 1)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.AprobadorPersonaId, m.Jefe)); // el proponente figura como aprobador
        await using var ctx = m.D.Admin();
        var repo = new Gente360.Infraestructura.HorasExtra.SolicitudHoraExtraRepositorio(ctx, null!, null!, null!, null!, null!, null!, null!);
        Assert.Equal(ResultadoResolucionHE.NoEsAprobador, await repo.AprobarAsync(m.Inst, id, m.Jefe, m.AdminUsuario));
        Assert.Equal(ResultadoResolucionHE.NoEsAprobador, await repo.RechazarAsync(m.Inst, id, m.Jefe, m.AdminUsuario, "x"));
    }

    [Fact]
    public async Task Persona_ajena_al_nivel_actual_no_aprueba()
    {
        var m = await Preparar("hea-ajeno");
        var id = await Solicitud(m);

        Assert.Equal(HttpStatusCode.NotFound, (await Aprobar(m.CAjeno, id)).StatusCode);   // fuera de la cadena: no sabe que existe
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m.CAut, id)).StatusCode);    // en la cadena pero no es su nivel
        Assert.Equal(1, (await Detalle(m.CAdmin, id)).Solicitud.NivelActual);
    }

    [Fact]
    public async Task Cadena_de_dos_niveles_avanza_y_la_ultima_aprobacion_resuelve()
    {
        var m = await Preparar("hea-cadena");
        var id = await Solicitud(m);

        var r1 = await Aprobar(m.CRh, id);
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var det = await Detalle(m.CAdmin, id);
        Assert.Equal(("EnAprobacion", 2), (det.Solicitud.Estado, det.Solicitud.NivelActual));
        Assert.DoesNotContain(id, await Bandeja(m.CRh));
        Assert.Contains(id, await Bandeja(m.CAut));
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m.CRh, id)).StatusCode); // ya no es su nivel

        Assert.Equal(HttpStatusCode.OK, (await Aprobar(m.CAut, id)).StatusCode);
        det = await Detalle(m.CAdmin, id);
        Assert.Equal("Aprobada", det.Solicitud.Estado);
        Assert.All(det.Cadena, p => Assert.Equal("Aprobado", p.Estado));
        await using var db = m.D.Admin();
        var s = await db.SolicitudesHoraExtra.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.NotNull(s.FechaResolucion);
        Assert.NotNull(s.ResueltoPor);
        Assert.Empty(await Bandeja(m.CAut));
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(m.CAut, id)).StatusCode);
    }

    [Fact]
    public async Task Rechazar_en_nivel_1_detiene_la_cadena_y_exige_motivo()
    {
        var m = await Preparar("hea-rech");
        var id = await Solicitud(m);

        Assert.Equal(HttpStatusCode.BadRequest, (await Rechazar(m.CRh, id, "  ")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Rechazar(m.CRh, id, "Sin presupuesto")).StatusCode);

        var det = await Detalle(m.CAdmin, id);
        Assert.Equal("Rechazada", det.Solicitud.Estado);
        Assert.Equal("Sin presupuesto", det.Cadena.Single(p => p.Orden == 1).Motivo);
        await using var db = m.D.Admin();
        var s = await db.SolicitudesHoraExtra.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal("Sin presupuesto", s.MotivoRechazo);
        Assert.NotNull(s.FechaResolucion);
        Assert.Empty(await Bandeja(m.CAut));
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(m.CRh, id)).StatusCode);
    }

    [Fact]
    public async Task Cancelar_solo_el_proponente_o_admin_y_solo_en_aprobacion()
    {
        var m = await Preparar("hea-canc");
        var id = await Solicitud(m);

        Assert.Equal(HttpStatusCode.NotFound, (await m.CAjeno.PostAsync($"/horas-extra/{id}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.CRh.PostAsync($"/horas-extra/{id}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await m.CJefe.PostAsync($"/horas-extra/{id}/cancelar", null)).StatusCode);
        Assert.Equal("Cancelada", (await Detalle(m.CAdmin, id)).Solicitud.Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await m.CJefe.PostAsync($"/horas-extra/{id}/cancelar", null)).StatusCode);

        var otra = await Solicitud(m);
        Assert.Equal(HttpStatusCode.NoContent, (await m.CAdmin.PostAsync($"/horas-extra/{otra}/cancelar", null)).StatusCode);
    }

    [Fact]
    public async Task Cancelada_no_resucita_al_aprobar_ni_rechazar_409()
    {
        var m = await Preparar("hea-resu");
        var id = await Solicitud(m);
        Assert.Equal(HttpStatusCode.NoContent, (await m.CJefe.PostAsync($"/horas-extra/{id}/cancelar", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(m.CRh, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Rechazar(m.CRh, id, "no")).StatusCode);
        Assert.Equal("Cancelada", (await Detalle(m.CAdmin, id)).Solicitud.Estado);
        await using var db = m.D.Admin();
        Assert.Equal(1, await db.Bitacora.CountAsync(b => b.EntidadId == id.ToString() && b.Entidad == "solicitudhoraextra"));
    }

    [Fact]
    public async Task Carrera_cancelar_en_curso_y_aprobar_concurrente_serializa_y_no_resucita()
    {
        var m = await Preparar("hea-carrera");
        var id = await Solicitud(m);

        // La cancelacion toma el bloqueo de la fila y aun no confirma.
        await using var dbCancel = m.D.Admin();
        await using var txCancel = await dbCancel.Database.BeginTransactionAsync();
        var n = await dbCancel.SolicitudesHoraExtra.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoSolicitudHoraExtra.Cancelada));
        Assert.Equal(1, n);

        // La aprobacion concurrente debe esperar al bloqueo (antes leia el estado viejo y lo pisaba).
        await using var ctx = m.D.Admin();
        var repo = new Gente360.Infraestructura.HorasExtra.SolicitudHoraExtraRepositorio(ctx, null!, null!, null!, null!, null!, null!, null!);
        var aprobar = repo.AprobarAsync(m.Inst, id, m.Rh, m.AdminUsuario);
        await Task.Delay(1500);
        Assert.False(aprobar.IsCompleted);

        await txCancel.CommitAsync();
        Assert.Equal(ResultadoResolucionHE.EstadoInvalido, await aprobar);
        Assert.Equal("Cancelada", (await Detalle(m.CAdmin, id)).Solicitud.Estado);
    }

    [Fact]
    public async Task Admin_ve_todas_las_EnAprobacion_y_puede_aprobar_por_bypass()
    {
        var m = await Preparar("hea-admin");
        var a = await Solicitud(m);
        var b = await Solicitud(m);
        await using (var db = m.D.Admin())
            await db.SolicitudesHoraExtra.Where(x => x.Id == b).ExecuteUpdateAsync(s => s.SetProperty(x => x.NivelActual, 2));

        var ids = await Bandeja(m.CAdmin);
        Assert.Contains(a, ids);
        Assert.Contains(b, ids);

        Assert.Equal(HttpStatusCode.OK, (await Aprobar(m.CAdmin, a)).StatusCode);
        Assert.Equal(2, (await Detalle(m.CAdmin, a)).Solicitud.NivelActual);
    }

    [Fact]
    public async Task Aprobador_de_la_cadena_ve_el_detalle_y_un_ajeno_no()
    {
        var m = await Preparar("hea-vis");
        var id = await Solicitud(m);

        Assert.Equal(HttpStatusCode.OK, (await m.CAut.GetAsync($"/horas-extra/{id}")).StatusCode); // nivel 2 aun sin su turno
        Assert.Equal(HttpStatusCode.NotFound, (await m.CAjeno.GetAsync($"/horas-extra/{id}")).StatusCode);
    }

    [Fact]
    public async Task Listar_filtra_por_estado_en_la_consulta()
    {
        var m = await Preparar("hea-lst");
        var a = await Solicitud(m);
        await Solicitud(m);
        Assert.Equal(HttpStatusCode.NoContent, (await m.CJefe.PostAsync($"/horas-extra/{a}/cancelar", null)).StatusCode);

        var canceladas = await m.CJefe.GetFromJsonAsync<List<SolDto>>("/horas-extra?estado=Cancelada");
        Assert.Equal(a, Assert.Single(canceladas!).Id);
        var enApr = await m.CAdmin.GetFromJsonAsync<List<SolDto>>("/horas-extra?estado=EnAprobacion");
        Assert.Single(enApr!);
    }

    // Inc 22: step-up en el aprobar de horas extra.
    [Fact]
    public async Task StepUp_aprobar_sin_cabeceras_400_y_con_clave_correcta_aprueba()
    {
        var m = await Preparar("hea-su");
        var id = await Solicitud(m);

        Assert.Equal(HttpStatusCode.BadRequest, (await m.CRh.PostAsync($"/horas-extra/{id}/aprobar", null)).StatusCode);
        var det = await Detalle(m.CAdmin, id);
        Assert.Equal(("EnAprobacion", 1), (det.Solicitud.Estado, det.Solicitud.NivelActual));

        Assert.Equal(HttpStatusCode.OK, (await Aprobar(m.CRh, id)).StatusCode);
        Assert.Equal(2, (await Detalle(m.CAdmin, id)).Solicitud.NivelActual);
    }
}
