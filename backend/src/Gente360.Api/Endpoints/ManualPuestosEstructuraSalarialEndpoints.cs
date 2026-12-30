using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Estructura salarial legal en la pestaña del Manual de Puestos (Inc 34, diseño §5.5, §5.6). Leer la pestaña = manual-puestos.ver;
/// los montos son reservados: solo viajan con planilla.ver (recurso reservado, sin bypass de administración) y el módulo
/// planillas activo. Sin eso solo salen identificación del puesto y de los pluses, y ni siquiera se consultan la escala ni los
/// valores. Lecturas: sin bitácora. La fecha es siempre hoy en Costa Rica.
/// </summary>
public static class ManualPuestosEstructuraSalarialEndpoints
{
    public sealed record PlusMonto(long PlusId, string Codigo, string Nombre, string? Tipo, string? Estado, string? MontoFijo, string? MontoPorUnidad);
    public sealed record PuestoSalarial(long PlazaId, string Puesto, string? EstadoBase, string? Esquema, string? Base, string? TotalFijo, IReadOnlyList<PlusMonto> Pluses);
    public sealed record EstructuraSalarialClase(bool VeMontos, IReadOnlyList<PuestoSalarial> Puestos);

    /// <summary>VigenteHasta es EXCLUSIVO (primer día sin el valor); igual a VigenteDesde = anulado.</summary>
    public sealed record ValorDto(long Id, long ColumnaId, string Columna, bool ColumnaRetirada, string? Modo, string? Numero, string? Texto,
        DateOnly VigenteDesde, DateOnly? VigenteHasta, long RegistradoPor, DateTimeOffset RegistradoEn, long? CerradoPor, DateTimeOffset? CerradoEn);
    public sealed record ColumnaValor(long ColumnaId, string Nombre, string TipoDato, int Orden, ValorDto? Vigente);
    public sealed record PlusDetalle(long PlusId, string Codigo, string Nombre, string? Tipo, string? Estado, string? MontoFijo, string? MontoPorUnidad,
        DateOnly? AsignadoDesde, IReadOnlyList<ColumnaValor>? Columnas, IReadOnlyList<ValorDto>? Historial);
    public sealed record EstructuraSalarialPuesto(bool VeMontos, PuestoSalarial Puesto, IReadOnlyList<PlusDetalle> Pluses);

    public static void MapManualPuestosEstructuraSalarial(this IEndpointRouteBuilder app)
    {
        var lectura = app.MapGroup("/manual-puestos").RequireAuthorization()
            .RequierePermiso(ManualPuestosParametrosEndpoints.Recurso, "ver");

        lectura.MapGet("/clases/{claseId:long}/estructura-salarial", async (long claseId, ContextoInstitucionPeticion ctx,
            IEstructuraPuestos estructura, IEstructuraSalarial salarial, IReloj reloj, HttpContext http, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var hoy = reloj.HoyCR();
            if (await estructura.PorClaseAsync(inst, claseId, hoy, ct) is not { } e) return Results.NotFound();
            if (!await VeMontosAsync(http, ct))
                return Results.Ok(new EstructuraSalarialClase(false, e.Puestos.Select(Reservado).ToList()));
            var ids = e.Puestos.Select(p => p.PlazaId).ToList();
            var calculado = ids.Count == 0
                ? new Dictionary<long, EstructuraPuesto>()
                : (await salarial.PuestosAsync(inst, ids, hoy, ct)).ToDictionary(k => k.Key, k => k.Value);
            return Results.Ok(new EstructuraSalarialClase(true,
                e.Puestos.Select(p => calculado.TryGetValue(p.PlazaId, out var s) ? Completo(p.Puesto, s) : Reservado(p)).ToList()));
        });

        lectura.MapGet("/puestos/{plazaId:long}/estructura-salarial", async (long plazaId, ContextoInstitucionPeticion ctx,
            IEstructuraPuestos estructura, IEstructuraSalarial salarial, PlanillasDbContext db, IReloj reloj, HttpContext http, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var hoy = reloj.HoyCR();
            if (await estructura.PuestoAsync(inst, plazaId, hoy, ct) is not { } fila) return Results.NotFound();
            if (!await VeMontosAsync(http, ct))
                return Results.Ok(new EstructuraSalarialPuesto(false, Reservado(fila),
                    fila.Pluses.Select(p => new PlusDetalle(p.PlusId, p.Codigo, p.Nombre, null, null, null, null, null, null, null)).ToList()));

            var s = await salarial.PuestoAsync(inst, plazaId, hoy, ct);
            var detalle = new List<PlusDetalle>();
            foreach (var p in s.Pluses)
            {
                var filas = await db.ValoresPlusPuesto.AsNoTracking()
                    .Where(v => v.InstitucionId == inst && v.PlusPuestoId == p.PlusPuestoId)
                    .OrderByDescending(v => v.VigenteDesde).ThenByDescending(v => v.Id).ToListAsync(ct);
                var columnas = await db.ColumnasEstructuraPlus.AsNoTracking()
                    .Where(c => c.InstitucionId == inst && c.PlusId == p.PlusId).ToDictionaryAsync(c => c.Id, ct);
                ValorDto Dto(ValorPlusPuesto v)
                {
                    var c = columnas.GetValueOrDefault(v.ColumnaId);
                    return new ValorDto(v.Id, v.ColumnaId, c?.Nombre ?? "", c?.RetiradaEn is not null, v.Modo?.ToString(),
                        v.ValorNumero?.ToString(CultureInfo.InvariantCulture), v.ValorTexto, v.VigenteDesde, v.VigenteHasta,
                        v.RegistradoPor, v.RegistradoEn, v.CerradoPor, v.CerradoEn);
                }
                var porId = filas.ToDictionary(v => v.Id);
                detalle.Add(new PlusDetalle(p.PlusId, p.Codigo, p.Nombre, p.Tipo.ToString(), p.Resultado.Estado.ToString(),
                    Dinero(p.Resultado.MontoFijo), Dinero(p.Resultado.MontoPorUnidad), p.AsignadoDesde,
                    p.Columnas.Select(c => new ColumnaValor(c.ColumnaId, c.Nombre, c.TipoDato.ToString(), c.Orden,
                        c.Valor is { } v && porId.TryGetValue(v.Id, out var f) ? Dto(f) : null)).ToList(),
                    filas.Select(Dto).ToList()));
            }
            return Results.Ok(new EstructuraSalarialPuesto(true, Completo(fila.Puesto, s), detalle));
        });
    }

    /// <summary>
    /// planilla.ver (reservado: la autorización de BD exige designación y confirmación, sin bypass de administración) Y el
    /// módulo planillas activo en la institución. Mismo patrón que VeMotivoAsync.
    /// </summary>
    internal static async Task<bool> VeMontosAsync(HttpContext http, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: { } inst }) return false;
        if (!http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, RecursosReservados.Planilla, "ver")) return false;
        var json = await http.RequestServices.GetRequiredService<Gente360DbContext>().Instituciones.AsNoTracking()
            .Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ct);
        return ModulosInstitucion.Activo(json ?? "[]", ModulosInstitucion.Planillas);
    }

    private static string? Dinero(decimal? m) => m?.ToString("0.00", CultureInfo.InvariantCulture);

    private static PuestoSalarial Reservado(PuestoFila f) =>
        new(f.PlazaId, f.Puesto, null, null, null, null,
            f.Pluses.Select(p => new PlusMonto(p.PlusId, p.Codigo, p.Nombre, null, null, null, null)).ToList());

    private static PuestoSalarial Completo(string puesto, EstructuraPuesto s) =>
        new(s.PlazaId, puesto, s.Base.Estado.ToString(), s.Base.Esquema?.ToString(), Dinero(s.Base.Monto), Dinero(s.TotalFijo),
            s.Pluses.Select(p => new PlusMonto(p.PlusId, p.Codigo, p.Nombre, p.Tipo.ToString(), p.Resultado.Estado.ToString(),
                Dinero(p.Resultado.MontoFijo), Dinero(p.Resultado.MontoPorUnidad))).ToList());
}
