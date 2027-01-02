using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Plazas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class AccionesPersonalSolicitudTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record AccionAlta(long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, long? UnidadId, string Jornada,
        string Condicion, DateOnly FechaEfectiva, string? Justificacion = null, long? PlazaIdDestino = null);
    private record SolDto(long Id, long PersonaId, string Estado, int NivelActual, long SolicitadoPor, long? UnidadId);
    private record PasoDto(int Orden, long AprobadorPersonaId, string Estado);
    private record DetalleDto(SolDto Solicitud, List<PasoDto> Cadena);
    private record PasoAlta(int Orden, long AprobadorPersonaId);
    private record AprobDto(long Id);

    private static readonly DateOnly Efectiva = new(2027, 1, 1);

    private sealed record Entorno(DatosTenant D, long Inst, long Raiz, long Hija, long Otra, long Jefe, long Sub, long Ajeno,
        long TipoTraslado, long TipoAprobId, long Aprobador1, long Aprobador2, HttpClient ClienteJefe, long JefeUsuario, long Plaza);

    private static async Task<long> Persona(DatosTenant d, long inst, string numero, long? unidad, bool nombramiento = true)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "ap-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        if (nombramiento)
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = p.Id, Puesto = "Profesional", Clase = "P1", UnidadId = unidad,
                Jornada = "Tiempo completo", Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2020, 1, 1),
                FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        return p.Id;
    }

    private async Task<Entorno> Preparar(string codigo, bool conPasos = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var raiz = await VacSiembra.Unidad(d, inst, "R", null);
        var hija = await VacSiembra.Unidad(d, inst, "H", raiz);
        var otra = await VacSiembra.Unidad(d, inst, "O", null);
        var jefe = await Persona(d, inst, "jefe", raiz);
        var sub = await Persona(d, inst, "sub", hija);
        var ajeno = await Persona(d, inst, "ajeno", otra);
        var ap1 = await Persona(d, inst, "ap1", otra);
        var ap2 = await Persona(d, inst, "ap2", otra);
        var uJefe = await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", jefe);
        var cJefe = d.Cliente(uJefe, inst);

        var admin = d.Cliente(await d.Usuario(inst, "adm@" + codigo + ".test", admin: true), inst);
        var ar = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-aprobacion", new { nombre = "Cadena" });
        var aprob = (await ar.Content.ReadFromJsonAsync<AprobDto>())!.Id;
        if (conPasos)
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/acciones-personal/config/tipos-aprobacion/{aprob}/pasos",
                new[] { new PasoAlta(1, ap1), new PasoAlta(2, ap2) })).StatusCode);
        var tr = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion",
            new { nombre = "Traslado", codigo = "TRA", clase = "Traslado", tipoAprobacionId = aprob });
        Assert.Equal(HttpStatusCode.Created, tr.StatusCode);
        var tipo = (await tr.Content.ReadFromJsonAsync<AprobDto>())!.Id;

        // El proponer solo EXIGE la plaza destino (no la valida: eso ocurre al aplicar). Sembramos una para enviarla.
        long plaza;
        await using (var db = d.Admin())
        {
            var pl = new Plaza
            {
                InstitucionId = inst, Numero = "P-" + codigo, Clase = "P1", Jornada = "Tiempo completo", UnidadId = otra,
                Condicion = Condicion.Propiedad, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Plazas.Add(pl);
            await db.SaveChangesAsync();
            plaza = pl.Id;
        }
        return new Entorno(d, inst, raiz, hija, otra, jefe, sub, ajeno, tipo, aprob, ap1, ap2, cJefe, uJefe, plaza);
    }

    private static AccionAlta Traslado(Entorno e, long persona, long destino) =>
        new(persona, e.TipoTraslado, "Profesional", "P1", destino, "Tiempo completo", "Propiedad", Efectiva, "Necesidad del servicio", e.Plaza);

    [Fact]
    public async Task Jefatura_propone_sobre_su_poblacion_y_se_snapshotea_la_cadena()
    {
        var e = await Preparar("apst-ok");
        var r = await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Sub, e.Otra));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<SolDto>())!;
        Assert.Equal("EnAprobacion", s.Estado);
        Assert.Equal(1, s.NivelActual);
        Assert.Equal(e.JefeUsuario, s.SolicitadoPor);

        var det = (await e.ClienteJefe.GetFromJsonAsync<DetalleDto>($"/acciones-personal/{s.Id}"))!;
        Assert.Equal([(1, e.Aprobador1), (2, e.Aprobador2)], det.Cadena.Select(p => (p.Orden, p.AprobadorPersonaId)));
        Assert.All(det.Cadena, p => Assert.Equal("Pendiente", p.Estado));
    }

    [Fact]
    public async Task Persona_fuera_de_poblacion_da_404_y_no_crea_nada()
    {
        var e = await Preparar("apst-fuera");
        var r = await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Ajeno, e.Raiz));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Empty((await e.ClienteJefe.GetFromJsonAsync<List<SolDto>>("/acciones-personal"))!);
        // sin poblacion alguna (usuario sin persona ligada) tampoco puede
        var sinPersona = e.D.Cliente(await e.D.UsuarioPoblacion(e.Inst, "nadie@apst-fuera.test", null), e.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await sinPersona.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Sub, e.Otra))).StatusCode);
    }

    [Fact]
    public async Task Regla_de_clase_incumplida_o_sin_nombramiento_vigente_da_409()
    {
        var e = await Preparar("apst-regla");
        // traslado a la misma unidad
        Assert.Equal(HttpStatusCode.Conflict, (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Sub, e.Hija))).StatusCode);
        // persona de la poblacion sin nombramiento vigente
        var sinNomb = await Persona(e.D, e.Inst, "sinnomb", e.Hija, nombramiento: false);
        Assert.Equal(HttpStatusCode.Conflict, (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, sinNomb, e.Otra))).StatusCode);
        Assert.Empty((await e.ClienteJefe.GetFromJsonAsync<List<SolDto>>("/acciones-personal"))!);
    }

    [Fact]
    public async Task Cuerpo_invalido_da_400()
    {
        var e = await Preparar("apst-400");
        Assert.Equal(HttpStatusCode.BadRequest, (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal",
            Traslado(e, e.Sub, e.Otra) with { Puesto = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal",
            Traslado(e, e.Sub, e.Otra) with { Condicion = "Inexistente" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal",
            Traslado(e, e.Sub, 999999))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal",
            Traslado(e, e.Sub, e.Otra) with { TipoAccionPersonalId = 999999 })).StatusCode);
    }

    [Fact]
    public async Task Snapshot_congelado_cambiar_la_cadena_no_altera_la_solicitud()
    {
        var e = await Preparar("apst-congelado");
        var s = (await (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Sub, e.Otra))).Content.ReadFromJsonAsync<SolDto>())!;

        var admin = e.D.Cliente(await e.D.Usuario(e.Inst, "adm2@apst-congelado.test", admin: true), e.Inst);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/acciones-personal/config/tipos-aprobacion/{e.TipoAprobId}/pasos",
            new[] { new PasoAlta(1, e.Jefe) })).StatusCode);

        var det = (await e.ClienteJefe.GetFromJsonAsync<DetalleDto>($"/acciones-personal/{s.Id}"))!;
        Assert.Equal([(1, e.Aprobador1), (2, e.Aprobador2)], det.Cadena.Select(p => (p.Orden, p.AprobadorPersonaId)));
    }

    [Fact]
    public async Task Tipo_de_aprobacion_sin_pasos_da_409()
    {
        var e = await Preparar("apst-sinpasos", conPasos: false);
        var r = await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Sub, e.Otra));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Empty((await e.ClienteJefe.GetFromJsonAsync<List<SolDto>>("/acciones-personal"))!);
    }

    [Fact]
    public async Task Proponente_cancela_mientras_esta_en_aprobacion_y_luego_da_409()
    {
        var e = await Preparar("apst-cancelar");
        var s = (await (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Sub, e.Otra))).Content.ReadFromJsonAsync<SolDto>())!;

        // otro usuario (ni proponente ni admin) no la ve ni la cancela
        var otro = e.D.Cliente(await e.D.UsuarioPoblacion(e.Inst, "otro@apst-cancelar.test", e.Ajeno), e.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PostAsync($"/acciones-personal/{s.Id}/cancelar", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await e.ClienteJefe.PostAsync($"/acciones-personal/{s.Id}/cancelar", null)).StatusCode);
        var det = (await e.ClienteJefe.GetFromJsonAsync<DetalleDto>($"/acciones-personal/{s.Id}"))!;
        Assert.Equal("Cancelada", det.Solicitud.Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await e.ClienteJefe.PostAsync($"/acciones-personal/{s.Id}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.ClienteJefe.PostAsync("/acciones-personal/999999/cancelar", null)).StatusCode);
    }

    [Fact]
    public async Task Seguimiento_proponente_ve_las_suyas_y_admin_las_de_la_institucion_y_filtra_por_estado()
    {
        var e = await Preparar("apst-seg");
        var s1 = (await (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Sub, e.Otra))).Content.ReadFromJsonAsync<SolDto>())!;
        var admin = e.D.Cliente(await e.D.Usuario(e.Inst, "adm3@apst-seg.test", admin: true), e.Inst);
        var s2 = (await (await admin.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Ajeno, e.Raiz))).Content.ReadFromJsonAsync<SolDto>())!;

        Assert.Equal([s1.Id], (await e.ClienteJefe.GetFromJsonAsync<List<SolDto>>("/acciones-personal"))!.Select(x => x.Id));
        Assert.Equal(new[] { s1.Id, s2.Id }.Order(), (await admin.GetFromJsonAsync<List<SolDto>>("/acciones-personal"))!.Select(x => x.Id).Order());
        await e.ClienteJefe.PostAsync($"/acciones-personal/{s1.Id}/cancelar", null);
        Assert.Equal([s2.Id], (await admin.GetFromJsonAsync<List<SolDto>>("/acciones-personal?estado=EnAprobacion"))!.Select(x => x.Id));
        Assert.Equal([s1.Id], (await admin.GetFromJsonAsync<List<SolDto>>("/acciones-personal?estado=Cancelada"))!.Select(x => x.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/acciones-personal?estado=Nada")).StatusCode);
        // el detalle de una ajena (ni proponente ni admin ni aprobador) no se ve
        Assert.Equal(HttpStatusCode.NotFound, (await e.ClienteJefe.GetAsync($"/acciones-personal/{s2.Id}")).StatusCode);
    }

    [Fact]
    public async Task Tipos_de_accion_lista_solo_activos()
    {
        var e = await Preparar("apst-tipos");
        var admin = e.D.Cliente(await e.D.Usuario(e.Inst, "adm4@apst-tipos.test", admin: true), e.Inst);
        await admin.PutAsJsonAsync($"/acciones-personal/config/tipos-accion/{e.TipoTraslado}",
            new { nombre = "Traslado", codigo = "TRA", clase = "Traslado", tipoAprobacionId = e.TipoAprobId, activo = false });
        await admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion",
            new { nombre = "Jornada", codigo = "CJ", clase = "CambioJornada", tipoAprobacionId = e.TipoAprobId });
        var lista = (await e.ClienteJefe.GetFromJsonAsync<List<AprobDto>>("/acciones-personal/tipos-accion"))!;
        Assert.Single(lista);
        Assert.DoesNotContain(lista, t => t.Id == e.TipoTraslado);
        // tipo inactivo no se puede proponer
        Assert.Equal(HttpStatusCode.BadRequest, (await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(e, e.Sub, e.Otra))).StatusCode);
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var a = await Preparar("apst-iso-a");
        var b = await Preparar("apst-iso-b");
        var s = (await (await a.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(a, a.Sub, a.Otra))).Content.ReadFromJsonAsync<SolDto>())!;
        var adminB = b.D.Cliente(await b.D.Usuario(b.Inst, "adm@apst-iso-b2.test", admin: true), b.Inst);

        Assert.Empty((await adminB.GetFromJsonAsync<List<SolDto>>("/acciones-personal"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync($"/acciones-personal/{s.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync($"/acciones-personal/{s.Id}/cancelar", null)).StatusCode);
        // proponer sobre una persona de otra institucion: 404
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsJsonAsync("/acciones-personal", Traslado(b, a.Sub, b.Raiz))).StatusCode);
        await using var db = a.D.Admin();
        Assert.Equal(0, await db.SolicitudesAccionPersonal.CountAsync(x => x.InstitucionId == b.Inst));
    }

    [Fact]
    public async Task Proponer_a_mano_una_clase_de_escala_da_409_y_no_se_lista()
    {
        var e = await Preparar("apst-escala");
        var admin = e.D.Cliente(await e.D.Usuario(e.Inst, "adm5@apst-escala.test", admin: true), e.Inst);
        var tr = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion",
            new { nombre = "Aumento por escala", codigo = "AES", clase = "AumentoEscala", tipoAprobacionId = e.TipoAprobId });
        Assert.Equal(HttpStatusCode.Created, tr.StatusCode);
        var tipo = (await tr.Content.ReadFromJsonAsync<AprobDto>())!.Id;

        var alta = new AccionAlta(e.Sub, tipo, "Profesional", "P1", e.Otra, "Tiempo completo", "Propiedad", Efectiva, "Escala", e.Plaza);
        var r = await e.ClienteJefe.PostAsJsonAsync("/acciones-personal", alta);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var cuerpo = await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("Las acciones de aumento por escala y de actualizaci\u00f3n de informaci\u00f3n se generan desde la escala salarial; no se crean a mano.",
            cuerpo.GetProperty("error").GetString());

        await using (var db = e.D.Admin())
            Assert.Equal(0, await db.SolicitudesAccionPersonal.CountAsync(x => x.InstitucionId == e.Inst));
        var lista = (await e.ClienteJefe.GetFromJsonAsync<List<AprobDto>>("/acciones-personal/tipos-accion"))!;
        Assert.DoesNotContain(lista, t => t.Id == tipo);
        Assert.Contains(lista, t => t.Id == e.TipoTraslado);
    }
}
