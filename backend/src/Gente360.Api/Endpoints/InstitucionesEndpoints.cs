using Gente360.Dominio.Instituciones;

namespace Gente360.Api.Endpoints;

public static partial class InstitucionesEndpoints
{
    public const string PoliticaAdminPlataforma = "AdminPlataforma";
    public const string RolAdminPlataforma = "admin_plataforma";

    public sealed record AltaInstitucion(
        string Nombre, TipoInstitucion? Tipo, string PaqueteNormativo,
        string? TerminologiaJson, string? MarcaJson, string? ModulosJson, string? Codigo = null);

    public sealed record InstitucionDto(
        long Id, string? Codigo, string Nombre, TipoInstitucion? Tipo, string PaqueteNormativo,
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

            string codigo;
            if (string.IsNullOrWhiteSpace(alta.Codigo))
                codigo = await GenerarCodigoAsync(alta.Nombre, repo, ct);
            else
            {
                codigo = alta.Codigo.Trim().ToLowerInvariant();
                if (!FormatoCodigo().IsMatch(codigo))
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                        { ["codigo"] = ["El c\u00f3digo debe tener 2 a 40 caracteres: min\u00fasculas, d\u00edgitos y guiones."] });
            }

            Institucion creada;
            try
            {
                creada = await repo.CrearAsync(new Institucion
                {
                    Codigo = codigo,
                    Nombre = alta.Nombre.Trim(),
                    Tipo = alta.Tipo.Value,
                    PaqueteNormativo = alta.PaqueteNormativo.Trim(),
                    TerminologiaJson = alta.TerminologiaJson ?? "{}",
                    MarcaJson = alta.MarcaJson ?? "{}",
                    ModulosJson = alta.ModulosJson ?? "[]",
                }, ct);
            }
            catch (CodigoInstitucionDuplicadoException)
            {
                return Results.Conflict(new { error = "Ya existe una instituci\u00f3n con ese c\u00f3digo." });
            }
            return Results.Created($"/plataforma/instituciones/{creada.Id}", Mapear(creada));
        });

        g.MapGet("/", async (IInstitucionRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ct)).Select(Mapear)));
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z0-9-]{2,40}$")]
    private static partial System.Text.RegularExpressions.Regex FormatoCodigo();

    private static async Task<string> GenerarCodigoAsync(string nombre, IInstitucionRepositorio repo, CancellationToken ct)
    {
        var decomp = nombre.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (var ch in decomp)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var baseSlug = sb.ToString().Trim('-');
        if (baseSlug.Length > 34) baseSlug = baseSlug[..34].Trim('-');
        if (baseSlug.Length < 2) baseSlug = "institucion";
        var codigo = baseSlug;
        for (var n = 2; await repo.ExisteCodigoAsync(codigo, ct); n++) codigo = $"{baseSlug}-{n}";
        return codigo;
    }

    private static InstitucionDto Mapear(Institucion i) =>
        new(i.Id, i.Codigo, i.Nombre, i.Tipo, i.PaqueteNormativo, i.TerminologiaJson, i.MarcaJson, i.ModulosJson);

    private static bool JsonValido(string? json)
    {
        if (json is null) return true;
        try { System.Text.Json.JsonDocument.Parse(json).Dispose(); return true; }
        catch (System.Text.Json.JsonException) { return false; }
    }
}
