using Gente360.Dominio.Instituciones;

namespace Gente360.Api.Endpoints;

public static class InstitucionesEndpoints
{
    public const string PoliticaAdminPlataforma = "AdminPlataforma";
    public const string RolAdminPlataforma = "admin_plataforma";

    public sealed record AltaInstitucion(
        string Nombre, TipoInstitucion? Tipo, string PaqueteNormativo,
        string? TerminologiaJson, string? MarcaJson, string? ModulosJson);

    public sealed record InstitucionDto(
        long Id, string Nombre, TipoInstitucion? Tipo, string PaqueteNormativo,
        string TerminologiaJson, string MarcaJson, string ModulosJson);

    public static void MapInstituciones(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/plataforma/instituciones").RequireAuthorization(PoliticaAdminPlataforma);

        g.MapPost("/", async (AltaInstitucion alta, IInstitucionRepositorio repo, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(alta.Nombre))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["nombre"] = ["El nombre es obligatorio."] });
            if (alta.Nombre.Trim().Length > 200)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["nombre"] = ["El nombre no puede exceder 200 caracteres."] });
            if (alta.Tipo is null || !Enum.IsDefined(alta.Tipo.Value))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["tipo"] = ["El tipo es obligatorio (Publico o Privado)."] });
            if (alta.PaqueteNormativo?.Trim().Length > 100)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["paqueteNormativo"] = ["El paquete normativo no puede exceder 100 caracteres."] });
            if (string.IsNullOrWhiteSpace(alta.PaqueteNormativo))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["paqueteNormativo"] = ["El paquete normativo es obligatorio."] });
            if (!JsonValido(alta.TerminologiaJson) || !JsonValido(alta.MarcaJson) || !JsonValido(alta.ModulosJson))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["json"] = ["Terminologia, marca y modulos deben ser JSON valido."] });

            var creada = await repo.CrearAsync(new Institucion
            {
                Nombre = alta.Nombre.Trim(),
                Tipo = alta.Tipo.Value,
                PaqueteNormativo = alta.PaqueteNormativo.Trim(),
                TerminologiaJson = alta.TerminologiaJson ?? "{}",
                MarcaJson = alta.MarcaJson ?? "{}",
                ModulosJson = alta.ModulosJson ?? "[]",
            }, ct);
            return Results.Created($"/plataforma/instituciones/{creada.Id}", Mapear(creada));
        });

        g.MapGet("/", async (IInstitucionRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ct)).Select(Mapear)));
    }

    private static InstitucionDto Mapear(Institucion i) =>
        new(i.Id, i.Nombre, i.Tipo, i.PaqueteNormativo, i.TerminologiaJson, i.MarcaJson, i.ModulosJson);

    private static bool JsonValido(string? json)
    {
        if (json is null) return true;
        try { System.Text.Json.JsonDocument.Parse(json).Dispose(); return true; }
        catch (System.Text.Json.JsonException) { return false; }
    }
}
