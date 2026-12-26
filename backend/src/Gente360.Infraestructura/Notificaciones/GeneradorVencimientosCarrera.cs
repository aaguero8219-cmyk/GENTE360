using System.Globalization;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Avisos de vencimiento de reconocimientos de carrera profesional (Inc 27): a los umbrales de
/// <see cref="ParametrosCarrera.DiasAviso"/> (por defecto 180/90/30) antes del ultimo dia de pago. Misma mecanica de
/// BANDA que <see cref="GeneradorVencimientos"/>: se escoge el umbral mas pequeno que cubre los dias restantes y la clave
/// <c>venc-carrera:&lt;reconocimientoId&gt;:&lt;umbral&gt;:&lt;usuarioId&gt;</c> evita re-avisar en la misma banda.
/// Solo reconocimientos Vigentes con vencimiento. Para cursos con puntos este aviso REEMPLAZA a venc_capacitacion.
/// </summary>
public sealed class GeneradorVencimientosCarrera(
    Gente360DbContext db,
    INotificacionRepositorio notificaciones,
    IEntregaRepositorio entregas,
    ResolutorDestinatarios resolutor)
{
    private static readonly int[] UmbralesPorDefecto = [180, 90, 30];
    private const string Tipo = "venc_carrera";

    public async Task<int> GenerarAsync(long inst, DateOnly hoy, CancellationToken ct = default)
    {
        var configurados = await db.ParametrosCarrera.AsNoTracking()
            .Where(p => p.InstitucionId == inst).Select(p => p.DiasAviso).FirstOrDefaultAsync(ct);
        var umbrales = (configurados is { Length: > 0 } ? configurados : UmbralesPorDefecto)
            .Where(u => u > 0).Distinct().OrderBy(u => u).ToArray();
        if (umbrales.Length == 0) return 0;

        var limite = hoy.AddDays(umbrales[^1]);
        var recs = await db.Reconocimientos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && r.Estado == EstadoReconocimiento.Vigente && !r.SinVencimiento
                && r.UltimoDiaPago != null && r.UltimoDiaPago >= hoy && r.UltimoDiaPago <= limite)
            .ToListAsync(ct);
        if (recs.Count == 0) return 0;

        var espec = CatalogoTiposNotificacion.Para(Tipo);
        if (espec is null) return 0;

        var creadas = 0;
        foreach (var r in recs)
        {
            var dias = r.UltimoDiaPago!.Value.DayNumber - hoy.DayNumber;
            var umbral = umbrales.First(u => dias <= u);
            var nombre = await NombreAtestadoAsync(inst, r, ct);
            var cuerpo = Cuerpo(nombre, r, dias);

            foreach (var uid in await DestinatariosAsync(inst, espec, r.PersonaId, ct))
            {
                var n = new Notificacion
                {
                    InstitucionId = inst, UsuarioId = uid, Tipo = Tipo, Severidad = espec.Severidad,
                    Titulo = "Reconocimiento de carrera por vencer",
                    Cuerpo = cuerpo,
                    Ruta = "/mi-expediente",
                    EntidadTipo = "carrera",
                    EntidadId = r.Id.ToString(),
                    ClaveDedup = $"venc-carrera:{r.Id}:{umbral}:{uid}",
                    Leida = false,
                    FechaCreacion = new DateTimeOffset(hoy.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                };
                if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
                {
                    creadas++;
                    if (espec.Canales.Count > 0) await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
                }
            }
        }
        return creadas;
    }

    private static string Cuerpo(string atestado, ReconocimientoCarrera r, int dias)
    {
        var inv = CultureInfo.InvariantCulture;
        var monto = (r.Puntos * r.ValorPuntoSnapshot).ToString("N2", inv);
        return $"El reconocimiento de carrera profesional \"{atestado}\" ({r.Puntos.ToString("0.##", inv)} puntos) " +
               $"deja de pagarse despu\u00e9s del {r.UltimoDiaPago!.Value.ToString("dd/MM/yyyy", inv)} (faltan {dias} d\u00edas). " +
               $"Monto mensual a dejar de percibir: \u20a1{monto}.";
    }

    private async Task<string> NombreAtestadoAsync(long inst, ReconocimientoCarrera r, CancellationToken ct)
    {
        if (r.AtestadoId is long id)
        {
            if (r.AtestadoTipo == "GradoAcademico")
            {
                var t = await db.GradosAcademicos.AsNoTracking().Where(g => g.Id == id && g.InstitucionId == inst).Select(g => g.Titulo).FirstOrDefaultAsync(ct);
                if (!string.IsNullOrWhiteSpace(t)) return t;
            }
            else if (r.AtestadoTipo == "Capacitacion")
            {
                var t = await db.Capacitaciones.AsNoTracking().Where(c => c.Id == id && c.InstitucionId == inst).Select(c => c.Nombre).FirstOrDefaultAsync(ct);
                if (!string.IsNullOrWhiteSpace(t)) return t;
            }
        }
        return r.ReferenciaAtestadoExterno ?? r.AtestadoTipo ?? "Atestado";
    }

    private async Task<HashSet<long>> DestinatariosAsync(long inst, EspecTipo espec, long personaId, CancellationToken ct)
    {
        var set = new HashSet<long>();
        foreach (var regla in espec.Destinos)
        {
            switch (regla)
            {
                case ReglaDestino.PersonaDeLaEntidad:
                    foreach (var uid in await db.Usuarios.Where(u => u.PersonaId == personaId && u.InstitucionId == inst)
                        .Select(u => u.Id).ToListAsync(ct)) set.Add(uid);
                    break;
                case ReglaDestino.RolConPermiso:
                    foreach (var uid in await resolutor.ResolverAsync(inst, regla, "", "", ct)) set.Add(uid);
                    break;
            }
        }
        return set;
    }
}
