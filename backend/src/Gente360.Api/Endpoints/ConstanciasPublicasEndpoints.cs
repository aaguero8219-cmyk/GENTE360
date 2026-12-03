using Gente360.Dominio.Constancias;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Verificacion publica de una constancia por su codigo (anonima, con limite por IP). Devuelve SOLO lo seguro de mostrar:
/// nunca salario, snapshot, numero ni PDF. Funciona entre instituciones a proposito: es la funcion del codigo.
/// </summary>
public static class ConstanciasPublicasEndpoints
{
    public const string PoliticaLimite = "constancias-publicas";

    public static void MapConstanciasPublicas(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/publico/constancias").AllowAnonymous().RequireRateLimiting(PoliticaLimite);

        g.MapGet("/{codigo}", async (string codigo, IVerificacionConstanciaRepositorio repo, CancellationToken ct) =>
        {
            if (await repo.ObtenerPorCodigoAsync(codigo, ct) is not { } v) return Results.NotFound();
            return Results.Ok(new
            {
                institucion = v.InstitucionNombre,
                persona = v.PersonaNombre,
                tipo = v.Tipo.ToString(),
                fechaEmision = v.FechaEmision,
                estado = v.Vigente ? "Vigente" : "Anulada",
                huella = v.HuellaSha256,
            });
        });
    }
}
