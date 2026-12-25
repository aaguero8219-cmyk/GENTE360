using System.Linq.Expressions;
using Gente360.Api.Seguridad;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Descripcion de puesto del Manual de Puestos (RQ 08-03/08-04): consulta, guardado del borrador y nueva version.
/// Lectura: autenticado. Escritura: manual-puestos.gestionar. La unicidad (una Vigente, una abierta por clase,
/// version unica) la imponen los indices unicos parciales de la tabla; aqui solo se traduce la violacion a 409.
/// </summary>
public static class ManualPuestosEndpoints
{
    public sealed record ItemAlta(string? Tipo, string? Texto);

    /// <summary>Categoria NO se acepta: se deriva del TipoCategoria del grado academico elegido.</summary>
    public sealed record DescripcionAlta(
        string? Proposito, string? ResultadosEsperados, string? ImpactoGestion, string? RelacionesTrabajo,
        string? ActivosEquipoMateriales, string? IndependenciaFuncional, string? SupervisionEjercida, string? MedioAmbiente,
        string? ExigenciasFisicas, long? CatalogoGradoAcademicoId, bool? PolizaFidelidad, string? PersonalACargo,
        string? Observacion, List<ItemAlta>? Items);

    public sealed record ItemDto(string Tipo, int Orden, string Texto);

    public sealed record DescripcionDto(
        long Id, long ClasePuestoId, int Version, string Estado, string CodigoClase, string Proposito, string ResultadosEsperados,
        string ImpactoGestion, string RelacionesTrabajo, string ActivosEquipoMateriales, string IndependenciaFuncional,
        string? SupervisionEjercida, string MedioAmbiente, string? ExigenciasFisicas, long? CatalogoGradoAcademicoId,
        bool PolizaFidelidad, string PersonalACargo, string? Categoria, string? Observacion, DateTimeOffset FechaCreacion,
        List<ItemDto> Items);

    private static readonly Expression<Func<DescripcionPuesto, bool>> EsAbierta = x =>
        x.Estado == EstadoDescripcionPuesto.Borrador || x.Estado == EstadoDescripcionPuesto.Pendiente || x.Estado == EstadoDescripcionPuesto.Devuelto;

    private const string MsgConflicto = "Ya existe una versi\u00f3n abierta de la descripci\u00f3n para esta clase (o fue creada por otra petici\u00f3n); reintente.";

    public static void MapManualPuestos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/manual-puestos/clases/{claseId:long}/descripcion").RequireAuthorization()
            .RequierePermisoEscritura(ManualPuestosParametrosEndpoints.Recurso, "gestionar");

        g.MapGet("/", async (long claseId, Gente360DbContext db, CancellationToken ct) =>
        {
            if (!await db.ClasesPuesto.AsNoTracking().AnyAsync(c => c.Id == claseId, ct)) return Results.NotFound();
            var x = await db.DescripcionesPuesto.AsNoTracking().Where(d => d.ClasePuestoId == claseId).Where(EsAbierta).FirstOrDefaultAsync(ct)
                ?? await db.DescripcionesPuesto.AsNoTracking()
                    .FirstOrDefaultAsync(d => d.ClasePuestoId == claseId && d.Estado == EstadoDescripcionPuesto.Vigente, ct);
            return x is null ? Results.NotFound() : Results.Ok(await Dto(db, x, ct));
        });

        g.MapPut("/", async (long claseId, DescripcionAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IContextoUsuario usuario, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var clase = await db.ClasesPuesto.AsNoTracking().FirstOrDefaultAsync(c => c.Id == claseId, ct);
            if (clase is null) return Results.NotFound();
            if (Validar(a) is { } err) return err;
            var items = new List<ItemDescripcionPuesto>();
            var porTipo = new Dictionary<TipoItemDescripcion, int>();
            foreach (var i in a.Items ?? [])
            {
                if (!Enum.TryParse<TipoItemDescripcion>(i.Tipo, true, out var tipo) || !Enum.IsDefined(tipo))
                    return CatalogosEndpoints.Invalido("items", "El tipo de \u00edtem no es v\u00e1lido (CompetenciaTransversal, CompetenciaGrupo, Experiencia, Capacitacion, Legal u Otro).");
                var texto = i.Texto?.Trim();
                if (string.IsNullOrEmpty(texto) || texto.Length > 2000)
                    return CatalogosEndpoints.Invalido("items", "Cada \u00edtem requiere un texto no vac\u00edo (m\u00e1ximo 2000 caracteres).");
                porTipo[tipo] = porTipo.GetValueOrDefault(tipo) + 1;
                items.Add(new ItemDescripcionPuesto { Tipo = tipo, Orden = porTipo[tipo], Texto = texto });
            }
            // RLS filtra el catalogo por institucion: un grado de otra institucion no existe aqui.
            var grado = await db.CatalogoGradosAcademicos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == a.CatalogoGradoAcademicoId, ct);
            if (grado is null || !grado.Activo)
                return CatalogosEndpoints.Invalido("catalogoGradoAcademicoId", "El grado acad\u00e9mico no existe o est\u00e1 inactivo.");

            var inst = ctx.InstitucionId!.Value;
            var x = await db.DescripcionesPuesto.Where(d => d.ClasePuestoId == claseId).Where(EsAbierta).FirstOrDefaultAsync(ct);
            string? anterior = null;
            if (x is { Estado: not (EstadoDescripcionPuesto.Borrador or EstadoDescripcionPuesto.Devuelto) })
                return Results.Conflict(new { error = "La versi\u00f3n est\u00e1 en aprobaci\u00f3n; dev\u00e9lvala para editarla." });
            if (x is null)
            {
                var max = await db.DescripcionesPuesto.Where(d => d.ClasePuestoId == claseId).MaxAsync(d => (int?)d.Version, ct) ?? 0;
                x = new DescripcionPuesto
                {
                    InstitucionId = inst, ClasePuestoId = claseId, Version = max + 1, Estado = EstadoDescripcionPuesto.Borrador,
                    CreadoPor = usuario.UsuarioId ?? 0, FechaCreacion = DateTimeOffset.UtcNow,
                };
                db.DescripcionesPuesto.Add(x);
            }
            else
            {
                anterior = $"v{x.Version}|{x.Estado}";
                db.ItemsDescripcionPuesto.RemoveRange(await db.ItemsDescripcionPuesto.Where(i => i.DescripcionPuestoId == x.Id).ToListAsync(ct));
            }
            Aplicar(x, a, clase.Codigo, grado);
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.SaveChangesAsync(ct);
                foreach (var i in items) { i.InstitucionId = inst; i.DescripcionPuestoId = x.Id; }
                db.ItemsDescripcionPuesto.AddRange(items);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { error = MsgConflicto });
            }
            await bitacora.Registrar("manual_puesto_descripcion_guardada", "descripcion_puesto", x.Id.ToString(), anterior, ct);
            return Results.Ok(await Dto(db, x, ct));
        });

        g.MapPost("/nueva-version", async (long claseId, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IContextoUsuario usuario, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var clase = await db.ClasesPuesto.AsNoTracking().FirstOrDefaultAsync(c => c.Id == claseId, ct);
            if (clase is null) return Results.NotFound();
            if (await db.DescripcionesPuesto.Where(d => d.ClasePuestoId == claseId).AnyAsync(EsAbierta, ct))
                return Results.Conflict(new { error = MsgConflicto });
            // Origen: la Vigente; si no hay, la version mas reciente de la clase.
            var origen = await db.DescripcionesPuesto.AsNoTracking().FirstOrDefaultAsync(d => d.ClasePuestoId == claseId && d.Estado == EstadoDescripcionPuesto.Vigente, ct)
                ?? await db.DescripcionesPuesto.AsNoTracking().Where(d => d.ClasePuestoId == claseId).OrderByDescending(d => d.Version).FirstOrDefaultAsync(ct);
            if (origen is null)
                return Results.Conflict(new { error = "La clase no tiene una descripci\u00f3n previa de la cual crear una nueva versi\u00f3n; guarde primero un borrador." });
            var max = await db.DescripcionesPuesto.Where(d => d.ClasePuestoId == claseId).MaxAsync(d => d.Version, ct);
            var inst = ctx.InstitucionId!.Value;
            var n = new DescripcionPuesto
            {
                InstitucionId = inst, ClasePuestoId = claseId, Version = max + 1, Estado = EstadoDescripcionPuesto.Pendiente,
                CodigoClase = clase.Codigo, Proposito = origen.Proposito, ResultadosEsperados = origen.ResultadosEsperados,
                ImpactoGestion = origen.ImpactoGestion, RelacionesTrabajo = origen.RelacionesTrabajo,
                ActivosEquipoMateriales = origen.ActivosEquipoMateriales, IndependenciaFuncional = origen.IndependenciaFuncional,
                SupervisionEjercida = origen.SupervisionEjercida, MedioAmbiente = origen.MedioAmbiente, ExigenciasFisicas = origen.ExigenciasFisicas,
                CatalogoGradoAcademicoId = origen.CatalogoGradoAcademicoId, PolizaFidelidad = origen.PolizaFidelidad,
                PersonalACargo = origen.PersonalACargo, Categoria = origen.Categoria, Observacion = origen.Observacion,
                CreadoPor = usuario.UsuarioId ?? 0, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.DescripcionesPuesto.Add(n);
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.SaveChangesAsync(ct);
                var items = await db.ItemsDescripcionPuesto.AsNoTracking().Where(i => i.DescripcionPuestoId == origen.Id).ToListAsync(ct);
                db.ItemsDescripcionPuesto.AddRange(items.Select(i => new ItemDescripcionPuesto
                    { InstitucionId = inst, DescripcionPuestoId = n.Id, Tipo = i.Tipo, Orden = i.Orden, Texto = i.Texto }));
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { error = MsgConflicto });
            }
            await bitacora.Registrar("manual_puesto_nueva_version", "descripcion_puesto", n.Id.ToString(),
                $"clase={clase.Codigo}|v{origen.Version}->v{n.Version}|Pendiente", ct);
            return Results.Created($"/manual-puestos/clases/{claseId}/descripcion", await Dto(db, n, ct));
        });
    }

    private static void Aplicar(DescripcionPuesto x, DescripcionAlta a, string codigoClase, CatalogoGradoAcademico grado)
    {
        x.CodigoClase = codigoClase;
        x.Proposito = a.Proposito!.Trim(); x.ResultadosEsperados = a.ResultadosEsperados!.Trim();
        x.ImpactoGestion = a.ImpactoGestion!.Trim(); x.RelacionesTrabajo = a.RelacionesTrabajo!.Trim();
        x.ActivosEquipoMateriales = a.ActivosEquipoMateriales!.Trim(); x.IndependenciaFuncional = a.IndependenciaFuncional!.Trim();
        x.MedioAmbiente = a.MedioAmbiente!.Trim(); x.PersonalACargo = a.PersonalACargo!.Trim();
        x.SupervisionEjercida = Vacio(a.SupervisionEjercida); x.ExigenciasFisicas = Vacio(a.ExigenciasFisicas); x.Observacion = Vacio(a.Observacion);
        x.PolizaFidelidad = a.PolizaFidelidad ?? false;
        x.CatalogoGradoAcademicoId = grado.Id;
        x.Categoria = grado.TipoCategoria.ToString(); // derivada, solo lectura para el cliente
    }

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static IResult? Validar(DescripcionAlta a)
    {
        (string Campo, string? Valor, string Nombre, int Max)[] req =
        [
            ("proposito", a.Proposito, "El prop\u00f3sito", 4000), ("resultadosEsperados", a.ResultadosEsperados, "Los resultados esperados", 4000),
            ("impactoGestion", a.ImpactoGestion, "El impacto de la gesti\u00f3n", 4000), ("relacionesTrabajo", a.RelacionesTrabajo, "Las relaciones de trabajo", 4000),
            ("activosEquipoMateriales", a.ActivosEquipoMateriales, "Los activos, equipo y materiales", 4000),
            ("independenciaFuncional", a.IndependenciaFuncional, "La independencia funcional", 4000), ("medioAmbiente", a.MedioAmbiente, "El medio ambiente", 4000),
            ("personalACargo", a.PersonalACargo, "El personal a cargo", 1000),
        ];
        foreach (var (campo, valor, nombre, max) in req)
            if (string.IsNullOrWhiteSpace(valor) || valor.Trim().Length > max)
                return CatalogosEndpoints.Invalido(campo, $"{nombre} es obligatorio (m\u00e1ximo {max} caracteres).");
        if (a.CatalogoGradoAcademicoId is not > 0)
            return CatalogosEndpoints.Invalido("catalogoGradoAcademicoId", "El grado acad\u00e9mico es obligatorio.");
        if ((a.SupervisionEjercida?.Length ?? 0) > 4000) return CatalogosEndpoints.Invalido("supervisionEjercida", "M\u00e1ximo 4000 caracteres.");
        if ((a.ExigenciasFisicas?.Length ?? 0) > 4000) return CatalogosEndpoints.Invalido("exigenciasFisicas", "M\u00e1ximo 4000 caracteres.");
        if ((a.Observacion?.Length ?? 0) > 2000) return CatalogosEndpoints.Invalido("observacion", "M\u00e1ximo 2000 caracteres.");
        return null;
    }

    private static async Task<DescripcionDto> Dto(Gente360DbContext db, DescripcionPuesto x, CancellationToken ct)
    {
        var items = await db.ItemsDescripcionPuesto.AsNoTracking().Where(i => i.DescripcionPuestoId == x.Id)
            .OrderBy(i => i.Tipo).ThenBy(i => i.Orden).ToListAsync(ct);
        return new DescripcionDto(x.Id, x.ClasePuestoId, x.Version, x.Estado.ToString(), x.CodigoClase, x.Proposito, x.ResultadosEsperados,
            x.ImpactoGestion, x.RelacionesTrabajo, x.ActivosEquipoMateriales, x.IndependenciaFuncional, x.SupervisionEjercida, x.MedioAmbiente,
            x.ExigenciasFisicas, x.CatalogoGradoAcademicoId, x.PolizaFidelidad, x.PersonalACargo, x.Categoria, x.Observacion, x.FechaCreacion,
            items.Select(i => new ItemDto(i.Tipo.ToString(), i.Orden, i.Texto)).ToList());
    }
}
