using Gente360.Dominio.ManualPuestos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Lectura del historial inmutable del Manual de Puestos (RQ 08-08): lista de versiones consolidadas de una clase,
/// detalle (solo campos modificados) y reporte PDF. Solo GET: el historial no se edita ni se borra. Lectura: autenticado;
/// el aislamiento por institucion lo impone la RLS. La version se identifica por (claseId, numero) porque el numero es por clase.
/// </summary>
public static class ManualPuestosHistorialEndpoints
{
    private static readonly EstadoDescripcionPuesto[] Consolidadas = [EstadoDescripcionPuesto.Vigente, EstadoDescripcionPuesto.Inhabilitada];

    public static void MapManualPuestosHistorial(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/manual-puestos").RequireAuthorization();

        g.MapGet("/clases/{claseId:long}/historial", async (long claseId, string? q, Gente360DbContext db, CancellationToken ct) =>
        {
            if (!await db.ClasesPuesto.AsNoTracking().AnyAsync(c => c.Id == claseId, ct)) return Results.NotFound();
            var filas = await Consultar(db, claseId).ToListAsync(ct);
            var txt = q?.Trim();
            var items = filas
                .Where(f => string.IsNullOrEmpty(txt)
                    || f.Usuario.Contains(txt, StringComparison.OrdinalIgnoreCase)
                    || f.Accion.Contains(txt, StringComparison.OrdinalIgnoreCase)
                    || f.Numero.ToString().Equals(txt, StringComparison.Ordinal))
                .Select(f => new { f.Id, f.Numero, fecha = f.Fecha, f.UsuarioId, usuario = f.Usuario, f.Accion })
                .ToList();
            return Results.Ok(new { items, total = items.Count });
        });

        g.MapGet("/historial/{numero:int}", async (int numero, long? claseId, Gente360DbContext db, CancellationToken ct) =>
        {
            if (claseId is null) return CatalogosEndpoints.Invalido("claseId", "Se requiere claseId.");
            var d = await Detalle(db, claseId.Value, numero, ct);
            return d is null ? Results.NotFound() : Results.Ok(new
            {
                d.Numero, d.Fecha, d.UsuarioId, usuario = d.Usuario, d.Accion, claseId = d.ClaseId, codigoClase = d.CodigoClase,
                cambios = d.Cambios.Select(c => new { c.Campo, c.ValorAnterior, c.ValorNuevo }),
            });
        });

        g.MapGet("/historial/{numero:int}/pdf", async (int numero, long? claseId, Gente360DbContext db, IGeneradorHistorialManualPuestoPdf pdf, CancellationToken ct) =>
        {
            if (claseId is null) return CatalogosEndpoints.Invalido("claseId", "Se requiere claseId.");
            var d = await Detalle(db, claseId.Value, numero, ct);
            if (d is null) return Results.NotFound();
            var bytes = pdf.Generar(new HistorialManualPdfDatos(d.CodigoClase, d.NombreClase, d.Numero, d.Fecha, d.Usuario, d.Accion,
                d.Cambios.Select(c => new CambioHistorialPdf(c.Campo, c.ValorAnterior, c.ValorNuevo)).ToList()));
            return Results.File(bytes, "application/pdf", fileDownloadName: $"manual-puestos-{d.CodigoClase}-v{d.Numero}.pdf");
        });
    }

    private sealed record Fila(long Id, int Numero, DateTimeOffset Fecha, long UsuarioId, string Usuario, string Accion);

    private sealed record DetalleFila(long ClaseId, string CodigoClase, string NombreClase, int Numero, DateTimeOffset Fecha, long UsuarioId,
        string Usuario, string Accion, List<CambioHistorialManualPuesto> Cambios);

    /// <summary>Solo versiones que llegaron a Vigente/Inhabilitada, de la mas reciente a la mas antigua.</summary>
    private static IQueryable<Fila> Consultar(Gente360DbContext db, long claseId) =>
        from h in db.HistorialesManualPuesto.AsNoTracking()
        join d in db.DescripcionesPuesto.AsNoTracking() on h.DescripcionPuestoId equals d.Id
        join u in db.Usuarios.AsNoTracking() on h.UsuarioId equals u.Id into us
        from u in us.DefaultIfEmpty()
        where h.ClasePuestoId == claseId && Consolidadas.Contains(d.Estado)
        orderby h.Numero descending
        select new Fila(h.Id, h.Numero, h.Fecha, h.UsuarioId, u == null ? "" : u.Nombre, h.Accion);

    private static async Task<DetalleFila?> Detalle(Gente360DbContext db, long claseId, int numero, CancellationToken ct)
    {
        var f = await (from h in db.HistorialesManualPuesto.AsNoTracking()
                       join d in db.DescripcionesPuesto.AsNoTracking() on h.DescripcionPuestoId equals d.Id
                       join c in db.ClasesPuesto.AsNoTracking() on h.ClasePuestoId equals c.Id
                       join u in db.Usuarios.AsNoTracking() on h.UsuarioId equals u.Id into us
                       from u in us.DefaultIfEmpty()
                       where h.ClasePuestoId == claseId && h.Numero == numero && Consolidadas.Contains(d.Estado)
                       select new { h.Id, c.Codigo, c.Nombre, h.Numero, h.Fecha, h.UsuarioId, Usuario = u == null ? "" : u.Nombre, h.Accion })
            .FirstOrDefaultAsync(ct);
        if (f is null) return null;
        var cambios = await db.CambiosHistorialManualPuesto.AsNoTracking().Where(x => x.HistorialId == f.Id).OrderBy(x => x.Campo).ToListAsync(ct);
        return new DetalleFila(claseId, f.Codigo, f.Nombre, f.Numero, f.Fecha, f.UsuarioId, f.Usuario, f.Accion, cambios);
    }
}
