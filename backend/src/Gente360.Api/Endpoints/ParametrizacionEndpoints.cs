using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Parametrizacion de la institucion actual (terminologia, marca, modulos). Solo admin de institucion.</summary>
public static class ParametrizacionEndpoints
{
    private const int MaxBytes = 64 * 1024;

    public static void MapParametrizacion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/parametrizacion").RequireAuthorization().RequiereAdminInstitucion();

        Mapear(g, "terminologia", JsonValueKind.Object,
            (db, id) => db.Instituciones.AsNoTracking().Where(i => i.Id == id).Select(i => i.TerminologiaJson),
            (id, json, db, ct) => db.Instituciones.Where(i => i.Id == id)
                .ExecuteUpdateAsync(b => b.SetProperty(i => i.TerminologiaJson, json), ct));
        Mapear(g, "marca", JsonValueKind.Object,
            (db, id) => db.Instituciones.AsNoTracking().Where(i => i.Id == id).Select(i => i.MarcaJson),
            (id, json, db, ct) => db.Instituciones.Where(i => i.Id == id)
                .ExecuteUpdateAsync(b => b.SetProperty(i => i.MarcaJson, json), ct));
        Mapear(g, "modulos", JsonValueKind.Array,
            (db, id) => db.Instituciones.AsNoTracking().Where(i => i.Id == id).Select(i => i.ModulosJson),
            (id, json, db, ct) => db.Instituciones.Where(i => i.Id == id)
                .ExecuteUpdateAsync(b => b.SetProperty(i => i.ModulosJson, json), ct));
    }

    private static void Mapear(RouteGroupBuilder g, string nombre, JsonValueKind forma,
        Func<Gente360DbContext, long?, IQueryable<string>> leer,
        Func<long, string, Gente360DbContext, CancellationToken, Task<int>> escribir)
    {
        g.MapGet($"/{nombre}", async (Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            var id = ctx.InstitucionId;
            var json = await leer(db, id).FirstOrDefaultAsync(ct);
            return json is null ? Results.NotFound() : Results.Content(json, "application/json");
        });

        g.MapPut($"/{nombre}", async (JsonElement cuerpo, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (cuerpo.ValueKind != forma)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { [nombre] = [forma == JsonValueKind.Array ? "Debe ser un arreglo JSON." : "Debe ser un objeto JSON."] });
            var json = cuerpo.GetRawText();
            if (json.Length > MaxBytes)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { [nombre] = ["El contenido excede el tama\u00f1o m\u00e1ximo (64 KB)."] });

            var id = ctx.InstitucionId!.Value;
            var anterior = await leer(db, id).FirstOrDefaultAsync(ct);
            if (anterior is null) return Results.NotFound();
            await escribir(id, json, db, ct);
            await bitacora.Registrar($"parametrizacion_{nombre}", "institucion", id.ToString(), anterior, ct);
            return Results.Content(json, "application/json");
        });
    }
}
