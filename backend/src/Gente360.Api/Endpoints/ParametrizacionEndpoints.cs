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
                .ExecuteUpdateAsync(b => b.SetProperty(i => i.ModulosJson, json), ct),
            LeerModulosBloqueandoAsync,
            // Planillas solo lo activa/desactiva la plataforma (con custodias): la institucion no puede cambiar su presencia.
            (anterior, nuevo) => ModulosInstitucion.Activo(anterior, ModulosInstitucion.Planillas)
                    != ModulosInstitucion.Activo(nuevo, ModulosInstitucion.Planillas)
                ? Results.Conflict(new { error = "Solo la administraci\u00f3n de la plataforma activa o desactiva el m\u00f3dulo de planillas." })
                : null);
    }

    /// <summary>
    /// Lee la lista de modulos bloqueando la fila (FOR UPDATE) dentro de la transaccion del llamador: serializa el cambio de
    /// la institucion con la activacion de planillas por la plataforma, para que ninguno pise la lista del otro.
    /// </summary>
    internal static Task<string?> LeerModulosBloqueandoAsync(Gente360DbContext db, long id, CancellationToken ct) =>
        db.Database.SqlQuery<string>($"SELECT modulos::text AS \"Value\" FROM institucion WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

    private static void Mapear(RouteGroupBuilder g, string nombre, JsonValueKind forma,
        Func<Gente360DbContext, long?, IQueryable<string>> leer,
        Func<long, string, Gente360DbContext, CancellationToken, Task<int>> escribir,
        Func<Gente360DbContext, long, CancellationToken, Task<string?>>? leerBloqueando = null,
        Func<string, string, IResult?>? validar = null)
    {
        g.MapGet($"/{nombre}", async (Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            var id = ctx.InstitucionId;
            var json = await leer(db, id).FirstOrDefaultAsync(ct);
            return json is null ? Results.NotFound() : Results.Content(json, "application/json");
        });

        g.MapPut($"/{nombre}", async (JsonElement cuerpo, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (cuerpo.ValueKind != forma)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { [nombre] = [forma == JsonValueKind.Array ? "Debe ser un arreglo JSON." : "Debe ser un objeto JSON."] });
            var json = cuerpo.GetRawText();
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { [nombre] = ["El contenido excede el tama\u00f1o m\u00e1ximo (64 KB en UTF-8)."] });

            var id = ctx.InstitucionId!.Value;
            // Cambio y auditoria ATOMICOS: misma transaccion sobre el contexto de la peticion (RNF-AUD-01).
            // Si la fila de bitacora no se puede escribir, el cambio se revierte. (Aqui no hay otros cambios
            // rastreados pendientes: ExecuteUpdate va directo a la BD.)
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var anterior = leerBloqueando is null ? await leer(db, id).FirstOrDefaultAsync(ct) : await leerBloqueando(db, id, ct);
            if (anterior is null) return Results.NotFound();
            if (validar?.Invoke(anterior, json) is { } rechazo) return rechazo;
            await escribir(id, json, db, ct);
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = id,
                UsuarioId = usuario.UsuarioId,
                Accion = $"parametrizacion_{nombre}",
                Entidad = "institucion",
                EntidadId = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ValorAnterior = anterior,
                ValorNuevo = json,
                Fecha = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Content(json, "application/json");
        });
    }
}
