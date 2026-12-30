using System.Globalization;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Novedades;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Inc 33.2: aviso <c>planilla_corte_proximo</c> (pase diario, tenant fijado) a quien calcula y a quien revisa planilla
/// (<c>RolConPermiso("planilla","calcular"|"revisar")</c>) cuando faltan <see cref="DiasAntes"/> dias para el corte de novedades de
/// un periodo Abierto y hay pendientes: novedades Propuestas o con Error que rigen hasta el fin del periodo, o esquemas salariales,
/// pluses, cuentas o creditos fiscales por revisar. Solo instituciones con planillas activo. El texto lleva el periodo, las fechas y
/// conteos, nunca montos. Idempotente por <c>plcorte:{periodoId}:{uid}</c>. Lee Gente 360 primero y planilla despues, sin
/// transacciones (una conexion a la vez).
/// </summary>
public sealed class GeneradorCortePlanillas(
    Gente360DbContext db,
    PlanillasDbContext planillas,
    INotificacionRepositorio notificaciones,
    IEntregaRepositorio entregas,
    ResolutorDestinatarios resolutor,
    IReloj reloj)
{
    public const string Tipo = "planilla_corte_proximo";

    /// <summary>Se avisa cuando hoy == fecha de corte de novedades menos estos dias.</summary>
    public const int DiasAntes = 2;

    private const string Entidad = "periodo_pago";
    private const string Ruta = "/planillas";

    public async Task<int> GenerarAsync(long inst, CancellationToken ct = default)
    {
        var modulos = await db.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ct);
        if (!ModulosInstitucion.Activo(modulos, ModulosInstitucion.Planillas)) return 0;
        var espec = CatalogoTiposNotificacion.Para(Tipo);
        if (espec is null) return 0;

        var hoy = reloj.HoyCR();
        var corte = hoy.AddDays(DiasAntes);
        var periodos = await planillas.Periodos.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Estado == EstadoPeriodo.Abierto && p.CorteNovedades == corte)
            .OrderBy(p => p.Id).ToListAsync(ct);
        if (periodos.Count == 0) return 0;

        // Insumos de personas por revisar (no dependen del periodo): esquemas, pluses, cuentas y creditos propuestos.
        var insumos = await planillas.PerfilesPago.AsNoTracking().CountAsync(x => x.InstitucionId == inst && x.Estado == EstadoPropuesta.Propuesto, ct)
                      + await planillas.ComponentesPersona.AsNoTracking().CountAsync(x => x.InstitucionId == inst && x.Estado == EstadoPropuesta.Propuesto, ct)
                      + await planillas.CuentasPago.AsNoTracking().CountAsync(x => x.InstitucionId == inst && x.Estado == EstadoPropuesta.Propuesto, ct)
                      + await planillas.CreditosFiscales.AsNoTracking().CountAsync(x => x.InstitucionId == inst && x.Estado == EstadoPropuesta.Propuesto, ct);

        var creadas = 0;
        foreach (var p in periodos)
        {
            var novedades = await planillas.Novedades.AsNoTracking()
                .CountAsync(n => n.InstitucionId == inst && n.FechaRige <= p.Hasta
                    && (n.Estado == EstadoNovedad.Propuesta || n.Estado == EstadoNovedad.Error), ct);
            if (novedades + insumos == 0) continue;

            var id = p.Id.ToString(CultureInfo.InvariantCulture);
            var cuerpo = $"El corte de novedades del periodo {p.Numero}/{p.Anio} (del {Fecha(p.Desde)} al {Fecha(p.Hasta)}) es el {Fecha(p.CorteNovedades)}. "
                         + $"Pendientes: {novedades} novedad(es) propuesta(s) o con error y {insumos} dato(s) de personas por revisar "
                         + "(esquemas salariales, pluses, cuentas y cr\u00e9ditos fiscales).";
            var destinatarios = new HashSet<long>();
            foreach (var regla in espec.Destinos)
                foreach (var uid in await resolutor.ResolverAsync(inst, regla, Entidad, id, ct))
                    destinatarios.Add(uid);

            foreach (var uid in destinatarios.Order())
            {
                var n = new Notificacion
                {
                    InstitucionId = inst, UsuarioId = uid, Tipo = Tipo, Severidad = espec.Severidad,
                    Titulo = "Se acerca el corte de novedades de planilla", Cuerpo = cuerpo, Ruta = Ruta,
                    EntidadTipo = Entidad, EntidadId = id, ClaveDedup = $"plcorte:{p.Id}:{uid}", Leida = false,
                    FechaCreacion = new DateTimeOffset(hoy.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                };
                // Solo se encola la entrega cuando la notificacion se CREO (EncolarAsync no es idempotente).
                if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
                {
                    creadas++;
                    if (espec.Canales.Count > 0) await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
                }
            }
        }
        return creadas;
    }

    private static string Fecha(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
