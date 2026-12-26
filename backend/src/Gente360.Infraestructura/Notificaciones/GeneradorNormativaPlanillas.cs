using System.Globalization;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Inc 28: avisa a cada institucion CON planillas activo (pase diario, tenant fijado) sobre la normativa nacional:
/// <list type="bullet">
/// <item><c>planilla_normativa_publicada</c>: una vez por parametro APROBADO cuya vigencia no ha terminado.</item>
/// <item><c>planilla_normativa_faltante</c>: desde que faltan <see cref="DiasAvisoFaltante"/> dias o menos para el
/// 1 de enero (17 de diciembre), por cada codigo de tramos sin un aprobado que cubra el 1 de enero siguiente; una vez
/// por codigo y anio.</item>
/// </list>
/// Destino: <c>RolConPermiso("planilla", "configurar")</c> (catalogo). El texto lleva codigo, norma y fecha, NUNCA montos
/// ni tasas. Idempotente por clave de deduplicacion (con el usuario destino, como los demas generadores). Lee la tabla
/// nacional con su politica lectura_general; no abre transacciones (una conexion a la vez).
/// </summary>
public sealed class GeneradorNormativaPlanillas(
    Gente360DbContext db,
    PlanillasDbContext planillas,
    INotificacionRepositorio notificaciones,
    IEntregaRepositorio entregas,
    ResolutorDestinatarios resolutor,
    IReloj reloj)
{
    public const string TipoPublicada = "planilla_normativa_publicada";
    public const string TipoFaltante = "planilla_normativa_faltante";

    /// <summary>15 dias o menos para el 1 de enero: desde el 17 de diciembre.</summary>
    public const int DiasAvisoFaltante = 15;

    /// <summary>Codigos de tramos que deben existir cada anio aunque aun no tengan ninguna propuesta.</summary>
    public static readonly IReadOnlyList<string> TramosObligatorios = ["RENTA_TRAMOS"];

    private const string Ruta = "/planillas";

    public async Task<int> GenerarAsync(long inst, CancellationToken ct = default)
    {
        var modulos = await db.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ct);
        if (!ModulosInstitucion.Activo(modulos, ModulosInstitucion.Planillas)) return 0;

        var hoy = reloj.HoyCR();
        var filas = await planillas.ParametrosNacionales.AsNoTracking()
            .Where(x => x.Estado != EstadoPropuesta.Rechazado)
            .Select(x => new { x.Id, x.Codigo, x.Tipo, x.Estado, x.Norma, x.VigenteDesde, x.VigenteHasta })
            .ToListAsync(ct);

        var creadas = 0;
        foreach (var p in filas.Where(x => x.Estado == EstadoPropuesta.Aprobado && (x.VigenteHasta is null || x.VigenteHasta > hoy)))
        {
            var cuerpo = $"La plataforma aprob\u00f3 el par\u00e1metro {p.Codigo} ({p.Norma}), vigente desde el {Fecha(p.VigenteDesde)}.";
            creadas += await AvisarAsync(inst, hoy, TipoPublicada, "Normativa de planilla aprobada", cuerpo,
                p.Id.ToString(CultureInfo.InvariantCulture), $"plnorm:pub:{p.Id}", ct);
        }

        var proximo = new DateOnly(hoy.Year + 1, 1, 1);
        if (proximo.DayNumber - hoy.DayNumber <= DiasAvisoFaltante)
        {
            var codigos = filas.Where(x => x.Tipo == TipoParametro.Tramos).Select(x => x.Codigo)
                .Concat(TramosObligatorios).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            foreach (var codigo in codigos)
            {
                bool Cubre(DateOnly? desde, DateOnly? hasta) => desde <= proximo && (hasta is null || proximo < hasta);
                var delCodigo = filas.Where(x => x.Codigo == codigo).ToList();
                if (delCodigo.Any(x => x.Estado == EstadoPropuesta.Aprobado && Cubre(x.VigenteDesde, x.VigenteHasta))) continue;

                var pendiente = delCodigo.Where(x => x.Estado == EstadoPropuesta.Propuesto && Cubre(x.VigenteDesde, x.VigenteHasta))
                    .OrderByDescending(x => x.VigenteDesde).FirstOrDefault();
                var norma = pendiente?.Norma ?? "sin propuesta registrada";
                var cuerpo = $"No hay un par\u00e1metro {codigo} aprobado para el {Fecha(proximo)}. Norma: {norma}.";
                var entidadId = $"{codigo}:{proximo.Year}";
                creadas += await AvisarAsync(inst, hoy, TipoFaltante, "Falta normativa de planilla para el pr\u00f3ximo a\u00f1o",
                    cuerpo, entidadId, $"plnorm:falta:{entidadId}", ct);
            }
        }
        return creadas;
    }

    private async Task<int> AvisarAsync(long inst, DateOnly hoy, string tipo, string titulo, string cuerpo, string entidadId,
        string clave, CancellationToken ct)
    {
        var espec = CatalogoTiposNotificacion.Para(tipo);
        if (espec is null) return 0;
        var destinatarios = new HashSet<long>();
        foreach (var regla in espec.Destinos)
            foreach (var uid in await resolutor.ResolverAsync(inst, regla, "parametro_nacional", entidadId, ct))
                destinatarios.Add(uid);

        var creadas = 0;
        foreach (var uid in destinatarios.Order())
        {
            var n = new Notificacion
            {
                InstitucionId = inst,
                UsuarioId = uid,
                Tipo = tipo,
                Severidad = espec.Severidad,
                Titulo = titulo,
                Cuerpo = cuerpo,
                Ruta = Ruta,
                EntidadTipo = "parametro_nacional",
                EntidadId = entidadId,
                ClaveDedup = $"{clave}:{uid}",
                Leida = false,
                FechaCreacion = new DateTimeOffset(hoy.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            };
            // Solo se encola la entrega cuando la notificacion se CREO (EncolarAsync no es idempotente).
            if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
            {
                creadas++;
                if (espec.Canales.Count > 0) await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
            }
        }
        return creadas;
    }

    private static string Fecha(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
