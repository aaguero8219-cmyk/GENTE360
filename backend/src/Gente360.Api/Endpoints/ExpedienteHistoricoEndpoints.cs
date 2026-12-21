using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Reportes;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Reporte historico del expediente por persona (JSON, XLSX, PDF). Gate expediente.ver + alcance de poblacion;
/// persona inexistente, de otra institucion o fuera de alcance responde 404 (sin fuga ni archivo vacio).
/// </summary>
public static class ExpedienteHistoricoEndpoints
{
    public static void MapExpedienteHistorico(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/expediente/historico", async (long id, DateOnly? corte, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, IExpedienteHistoricoConsulta consulta, IReloj reloj, CancellationToken ct) =>
        {
            var dto = await CargarAsync(id, corte, http, ctx, personas, alcance, consulta, reloj, ct);
            return dto.Error ?? Results.Ok(dto.Datos);
        }).RequireAuthorization();

        app.MapGet("/personas/{id:long}/expediente/historico.xlsx", async (long id, DateOnly? corte, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, IExpedienteHistoricoConsulta consulta, IGeneradorExpedienteHistoricoXls xls,
            IReloj reloj, CancellationToken ct) =>
        {
            var dto = await CargarAsync(id, corte, http, ctx, personas, alcance, consulta, reloj, ct);
            return dto.Error ?? Results.File(xls.Generar(dto.Datos!),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileDownloadName: $"expediente-historico-{id}.xlsx");
        }).RequireAuthorization();

        app.MapGet("/personas/{id:long}/expediente/historico.pdf", async (long id, DateOnly? corte, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, IExpedienteHistoricoConsulta consulta, IGeneradorExpedienteHistoricoPdf pdf,
            IReloj reloj, CancellationToken ct) =>
        {
            var dto = await CargarAsync(id, corte, http, ctx, personas, alcance, consulta, reloj, ct);
            return dto.Error ?? Results.File(pdf.Generar(dto.Datos!), "application/pdf", fileDownloadName: $"expediente-historico-{id}.pdf");
        }).RequireAuthorization();
    }

    private static async Task<(ExpedienteHistorico? Datos, IResult? Error)> CargarAsync(long id, DateOnly? corte, HttpContext http,
        ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, IAlcancePoblacion alcance, IExpedienteHistoricoConsulta consulta,
        IReloj reloj, CancellationToken ct)
    {
        if (await VacacionesEndpoints.ActorConPermiso(http, ctx, "expediente", "ver", ct) is not { } actor)
            return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        var inst = ctx.InstitucionId!.Value;
        if (await personas.ObtenerAsync(inst, id, ct) is null
            || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return (null, Results.NotFound());
        return (await consulta.ObtenerAsync(inst, id, corte ?? reloj.HoyCR(), ct), null);
    }
}
