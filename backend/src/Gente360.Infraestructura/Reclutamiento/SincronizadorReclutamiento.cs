using Microsoft.Extensions.DependencyInjection;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gente360.Infraestructura.Reclutamiento;

public sealed class SincronizadorReclutamiento(Gente360DbContext db, ContextoInstitucionPeticion ctx, IReloj reloj,
    IServiceProvider sp) : ISincronizadorReclutamiento
{
    public const int TamanoLote = 2000;

    public async Task<ResultadoSync> SincronizarTodoAsync(CancellationToken ct)
    {
        var inst = ctx.InstitucionId ?? throw new InvalidOperationException("Sin instituci\u00f3n en contexto.");
        var cliente = sp.GetService<IClienteReclutamiento>();
        if (cliente is null)
            return new ResultadoSync(0, 0, [], "La integraci\u00f3n con Reclutamiento no est\u00e1 habilitada.");

        var rechazados = new List<RechazoRs>();
        int unidadesEnviadas = 0, plazasEnviadas = 0;
        try
        {
            // Unidades ANTES que plazas (las plazas referencian unidades por codigo).
            var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst && u.Activo)
                .OrderBy(u => u.Codigo).ToListAsync(ct);
            var dtoUnidades = unidades.Select(MapeadorCatalogoReclutamiento.AUnidadRs).ToList();
            var ru = await cliente.PutUnidadesAsync(dtoUnidades, false, ct);
            rechazados.AddRange(ru.Rechazados);
            unidadesEnviadas = dtoUnidades.Count - ru.Rechazados.Count;

            var codigos = unidades.ToDictionary(u => u.Id, u => u.Codigo);
            var hoy = reloj.HoyCR();
            var clases = await db.ClasesPuesto.AsNoTracking().Where(c => c.InstitucionId == inst)
                .ToDictionaryAsync(c => c.Id, c => c.Nombre, ct);
            // Nombramiento vigente por plaza: [desde, hasta) contiene hoy; ocupante = nombre de la persona.
            var vigentes = await (from n in db.Nombramientos.AsNoTracking()
                                  join pe in db.Personas.AsNoTracking() on n.PersonaId equals pe.Id
                                  where n.InstitucionId == inst && n.PlazaId != null && n.VigenciaDesde <= hoy
                                        && (n.VigenciaHasta == null || n.VigenciaHasta > hoy)
                                  select new { PlazaId = n.PlazaId!.Value, n.VigenciaDesde, n.EsSustitucion, pe.Nombre, pe.PrimerApellido, pe.SegundoApellido })
                .ToListAsync(ct);
            // Inc 30: con propietario ausente cubierto hay ordinario + sustituto; se envia el ordinario si existe.
            var ocupantes = vigentes.GroupBy(v => v.PlazaId).ToDictionary(g => g.Key, g =>
            {
                var v = g.OrderBy(x => x.EsSustitucion).ThenByDescending(x => x.VigenciaDesde).First();
                return string.Join(' ', new[] { v.Nombre, v.PrimerApellido, v.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
            });

            var plazas = await db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst).OrderBy(p => p.Numero).ToListAsync(ct);
            var dtoPlazas = plazas.Select(p => MapeadorCatalogoReclutamiento.APlazaRs(
                p,
                p.UnidadId is { } uid && codigos.TryGetValue(uid, out var cod) ? cod : "",
                ocupantes.ContainsKey(p.Id),
                ocupantes.GetValueOrDefault(p.Id),
                p.ClaseDePuestoId is { } cid ? clases.GetValueOrDefault(cid) : null)).ToList();

            foreach (var lote in dtoPlazas.Chunk(TamanoLote))
            {
                var rp = await cliente.PutPlazasAsync(lote, false, ct);
                rechazados.AddRange(rp.Rechazados);
                plazasEnviadas += lote.Length - rp.Rechazados.Count;
            }
            return new ResultadoSync(unidadesEnviadas, plazasEnviadas, rechazados);
        }
        catch (ErrorReclutamientoException ex)
        {
            if (ex.Detalle is { } d) rechazados.AddRange(d);
            sp.GetService<ILoggerFactory>()?.CreateLogger("Reclutamiento").LogWarning(ex, "Reclutamiento rechaz\u00f3 la sincronizaci\u00f3n de cat\u00e1logos.");
            return new ResultadoSync(unidadesEnviadas, plazasEnviadas, rechazados, "Reclutamiento rechaz\u00f3 la solicitud.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // Fallo de red/tiempo de espera del cliente; una cancelacion de la propia peticion NO se traga.
            sp.GetService<ILoggerFactory>()?.CreateLogger("Reclutamiento").LogWarning(ex, "No se pudo contactar a Reclutamiento al sincronizar cat\u00e1logos.");
            return new ResultadoSync(unidadesEnviadas, plazasEnviadas, rechazados,
                "No se pudo contactar a Reclutamiento. Intente de nuevo.");
        }
    }
}
