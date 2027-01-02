using System.Globalization;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Novedades;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas;

/// <summary>
/// Reporte de datos faltantes de la planilla a una fecha (Inc 33.2, R1, R2, R3, R14). Solo informa: Bloquea = el Inc 35 no podra
/// calcular a esa persona; Alerta = se calcula y se informa. Los datos de la plaza, la escala y la jornada se revisan por
/// nombramiento vigente (un titular ausente y su sustituto son filas independientes); los de la persona (esquema, pluses, cuenta,
/// creditos, novedades) una sola vez por persona. La escala manda (D1): sin escala aprobada se informa escala_sin_monto y no se
/// compara; si difiere del monto de la plaza, Alerta diferencia_plaza_escala (nunca Bloquea).
/// Los mensajes nunca llevan montos ni datos del dependiente (T7): la referencia de un credito es su id.
/// Orden de lectura: Gente 360 primero (insumos y dependientes), planilla despues; una consulta por tabla, sin transacciones.
/// </summary>
public sealed class ReporteDatosFaltantes(IFuenteInsumos fuente, IEscalaSalarial escala, Gente360DbContext gente, PlanillasDbContext db,
    IGeneradorAccionesEscala? aumentos = null)
    : IReporteDatosFaltantes
{
    public async Task<IReadOnlyList<DatoFaltante>> GenerarAsync(long inst, DateOnly fecha, CancellationToken ct)
    {
        // ---- Gente 360 (solo lectura)
        var insumos = await fuente.NombramientosVigentesAsync(inst, fecha, ct);
        var personas = insumos.Select(x => x.PersonaId).Distinct().ToList();
        var dependientes = personas.Count == 0
            ? []
            : (await gente.DependientesFamiliares.AsNoTracking()
                    .Where(d => d.InstitucionId == inst && d.Activo && personas.Contains(d.PersonaId))
                    .Select(d => new { d.PersonaId, d.NumeroIdentificacion })
                    .ToListAsync(ct))
                .Select(d => (d.PersonaId, Identificacion: CreditoFiscal.NormalizarIdentificacion(d.NumeroIdentificacion)))
                .ToHashSet();

        // ---- Planilla
        var salida = new List<DatoFaltante>();
        var hayCalendario = await db.Periodos.AsNoTracking()
            .AnyAsync(p => p.InstitucionId == inst && p.Desde <= fecha && p.Hasta >= fecha, ct);
        if (!hayCalendario)
            salida.Add(new DatoFaltante("sin_calendario", SeveridadDato.Bloquea, null, null,
                $"Ning\u00fan periodo del calendario de pagos cubre el {Fecha(fecha)}.", Fecha(fecha)));
        if (insumos.Count == 0) return salida;

        var perfiles = await db.PerfilesPago.AsNoTracking()
            .Where(x => x.InstitucionId == inst && personas.Contains(x.PersonaId) && x.Estado == EstadoPropuesta.Aprobado
                && x.VigenteDesde <= fecha && (x.VigenteHasta == null || x.VigenteHasta > fecha))
            .ToListAsync(ct);
        var componentes = await db.ComponentesPersona.AsNoTracking()
            .Where(c => c.InstitucionId == inst && personas.Contains(c.PersonaId) && c.Estado == EstadoPropuesta.Aprobado
                && c.VigenteDesde <= fecha && (c.VigenteHasta == null || c.VigenteHasta > fecha))
            .Join(db.Pluses.AsNoTracking().Where(p => p.InstitucionId == inst), c => c.PlusId, p => p.Id,
                (c, p) => new { c.Id, c.PersonaId, p.Codigo, p.ConceptoId })
            .ToListAsync(ct);
        // Inc 38 (revision I-4): traslados a Global aplicados; se avisan si su Global sigue rigiendo y la persona ya no esta en
        // esa categoria. No se filtra por restituido_desde: una fila marcada puede no haber acotado el Global (conflicto al
        // restituir) y el aviso de abajo solo salta si ese Global es el perfil vigente. Tampoco por anulado_en: una reversion
        // (cambio de categoria en o antes de rige) anula la fila aunque no haya podido anular su Global (conflicto); si lo anulo,
        // el Global ya no es el perfil vigente y el aviso se calla solo.
        var traslados = await db.SalariosReconocidos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && personas.Contains(r.PersonaId) && r.Resultado == ResultadoAumento.AumentoConTraslado
                && r.AplicadoEn != null && r.PerfilGlobalId != null)
            .Select(r => new { r.AccionId, r.PersonaId, r.CategoriaSalarialId, r.PerfilGlobalId })
            .ToListAsync(ct);
        var conceptos = componentes.Where(c => c.ConceptoId != null).Select(c => c.ConceptoId!.Value).Distinct().ToList();
        var versiones = conceptos.Count == 0
            ? []
            : await db.ConceptoVersiones.AsNoTracking()
                .Where(v => v.InstitucionId == inst && conceptos.Contains(v.ConceptoId) && v.Estado == EstadoPropuesta.Aprobado)
                .ToListAsync(ct);
        var novedades = await db.Novedades.AsNoTracking()
            .Where(n => n.InstitucionId == inst && personas.Contains(n.PersonaId)
                && (n.Estado == EstadoNovedad.Error
                    || (n.Estado == EstadoNovedad.Propuesta && n.FechaRige <= fecha)
                    || (n.Estado == EstadoNovedad.Recibida && n.Origen == OrigenNovedad.Carrera && n.FechaRige <= fecha)))
            .Select(n => new { n.Id, n.PersonaId, n.Estado, n.Origen, n.Tipo, n.FechaRige })
            .ToListAsync(ct);
        // Sin traer el IBAN cifrado: basta saber si hay una cuenta que rige o una por revisar.
        var cuentas = await db.CuentasPago.AsNoTracking()
            .Where(c => c.InstitucionId == inst && personas.Contains(c.PersonaId)
                && (c.Estado == EstadoPropuesta.Propuesto
                    || (c.Estado == EstadoPropuesta.Aprobado && c.VigenteDesde <= fecha && (c.VigenteHasta == null || c.VigenteHasta > fecha))))
            .Select(c => new { c.Id, c.PersonaId, c.Estado })
            .ToListAsync(ct);
        // Creditos que rigen en TODA la institucion (un mismo dependiente declarado por dos personas se informa en ambas) y los
        // propuestos de las personas del reporte.
        var creditos = await db.CreditosFiscales.AsNoTracking()
            .Where(c => c.InstitucionId == inst
                && ((c.Estado == EstadoPropuesta.Aprobado && c.VigenteDesde <= fecha && (c.VigenteHasta == null || c.VigenteHasta > fecha))
                    || (c.Estado == EstadoPropuesta.Propuesto && personas.Contains(c.PersonaId))))
            .Select(c => new { c.Id, c.PersonaId, c.Estado, c.DependienteIdentificacion })
            .ToListAsync(ct);
        var rigen = creditos.Where(c => c.Estado == EstadoPropuesta.Aprobado).ToList();
        var duplicados = rigen
            .GroupBy(c => c.DependienteIdentificacion, StringComparer.Ordinal)
            .Where(g => g.Select(c => c.PersonaId).Distinct().Count() > 1)
            .SelectMany(g => g.Select(c => c.Id))
            .ToHashSet();

        foreach (var grupo in insumos.GroupBy(x => x.PersonaId))
        {
            var primero = grupo.First();
            void Dato(string codigo, SeveridadDato sev, string mensaje, string? referencia) =>
                salida.Add(new DatoFaltante(codigo, sev, primero.PersonaId, primero.Nombre, mensaje, referencia));

            var perfil = perfiles.Where(p => p.PersonaId == grupo.Key).OrderByDescending(p => p.VigenteDesde).FirstOrDefault();

            // Por nombramiento: plaza, escala, jornada y coherencia del esquema con la categoria de la plaza.
            foreach (var n in grupo)
            {
                await PlazaYEscalaAsync(inst, fecha, n, Dato, ct);
                if (n.JornadaId is null)
                    Dato("jornada_sin_catalogo", SeveridadDato.Bloquea, "El nombramiento no tiene una jornada del cat\u00e1logo.", Texto(n.NombramientoId));
                if (perfil is not null && n.TipoCategoria is { } tipo && Sugerido(tipo) != perfil.Esquema)
                    Dato("perfil_distinto_de_categoria", SeveridadDato.Alerta,
                        $"El esquema salarial de la persona es {perfil.Esquema} y la categor\u00eda de la plaza sugiere {Sugerido(tipo)}.", Texto(perfil.Id));
            }

            // Por persona.
            // Revision I-4 (decision abierta del usuario, §11 ter): el Global vigente nacio de un traslado de una categoria en la que
            // la persona ya no esta (cambio en o antes de rige, o reingreso en otra categoria). Se calcula igual; RH lo regulariza.
            foreach (var t in traslados.Where(t => t.PersonaId == grupo.Key && t.PerfilGlobalId == perfil?.Id
                         && !grupo.Any(n => n.CategoriaSalarialId == t.CategoriaSalarialId)).OrderBy(t => t.AccionId))
                Dato("traslado_global_otra_categoria", SeveridadDato.Alerta,
                    "El salario global vigente de la persona proviene de un traslado en una categor\u00eda salarial en la que ya no est\u00e1; rev\u00edselo.",
                    Texto(t.AccionId));
            if (perfil is null)
                Dato("sin_perfil_pago", SeveridadDato.Bloquea, "La persona no tiene un esquema salarial aprobado que rija a la fecha.", Texto(grupo.Key));

            var global = perfil?.Esquema == EsquemaSalarial.Global;
            foreach (var c in componentes.Where(c => c.PersonaId == grupo.Key).OrderBy(c => c.Id))
            {
                var version = c.ConceptoId is { } cid ? ConceptoVersion.VigenteEn(versiones.Where(v => v.ConceptoId == cid), fecha) : null;
                if (version is null)
                    Dato("componente_concepto_no_vigente", SeveridadDato.Bloquea,
                        $"El plus {c.Codigo} reconocido a la persona no tiene un concepto con versi\u00f3n aprobada vigente.", Texto(c.Id));
                else if (global && !version.PermiteSalarioGlobal)
                    Dato("componente_excluido_global", SeveridadDato.Bloquea,
                        $"El plus {c.Codigo} no se admite con salario global.", Texto(c.Id));
            }

            var propias = novedades.Where(x => x.PersonaId == grupo.Key).ToList();
            if (global)
            {
                // Carrera vigente: la ultima novedad de carrera recibida a la fecha no es una baja.
                var ultima = propias.Where(x => x.Origen == OrigenNovedad.Carrera && x.Estado == EstadoNovedad.Recibida)
                    .OrderByDescending(x => x.FechaRige).ThenByDescending(x => x.Id).FirstOrDefault();
                if (ultima is not null && ultima.Tipo != TipoNovedadPlanilla.CarreraBaja)
                    Dato("carrera_con_global", SeveridadDato.Alerta, "La persona tiene salario global y carrera profesional vigente.", Texto(ultima.Id));
            }

            var propiasCuentas = cuentas.Where(x => x.PersonaId == grupo.Key).ToList();
            if (!propiasCuentas.Any(x => x.Estado == EstadoPropuesta.Aprobado))
                Dato("sin_cuenta", SeveridadDato.Bloquea, "La persona no tiene una cuenta de pago aprobada que rija a la fecha.", Texto(grupo.Key));
            foreach (var c in propiasCuentas.Where(x => x.Estado == EstadoPropuesta.Propuesto).OrderBy(x => x.Id))
                Dato("cuenta_por_revisar", SeveridadDato.Alerta, "La persona tiene una cuenta de pago pendiente de revisi\u00f3n.", Texto(c.Id));

            foreach (var c in creditos.Where(x => x.PersonaId == grupo.Key).OrderBy(x => x.Id))
            {
                if (c.Estado == EstadoPropuesta.Propuesto)
                {
                    Dato("credito_por_validar", SeveridadDato.Alerta,
                        "La persona tiene un cr\u00e9dito fiscal pendiente de validaci\u00f3n por la persona responsable.", Texto(c.Id));
                    continue;
                }
                if (duplicados.Contains(c.Id))
                    Dato("credito_duplicado", SeveridadDato.Alerta,
                        "Otra persona de la instituci\u00f3n tiene un cr\u00e9dito fiscal vigente por el mismo dependiente.", Texto(c.Id));
                if (!dependientes.Contains((c.PersonaId, c.DependienteIdentificacion)))
                    Dato("credito_dependiente_sin_registro", SeveridadDato.Alerta,
                        "Un cr\u00e9dito fiscal vigente no corresponde a un dependiente activo en el expediente; rev\u00edselo (no se cerr\u00f3).", Texto(c.Id));
            }

            foreach (var x in propias.Where(x => x.Origen == OrigenNovedad.Manual && x.Estado == EstadoNovedad.Propuesta).OrderBy(x => x.Id))
                Dato("novedad_sin_aprobar", SeveridadDato.Alerta,
                    $"Hay una novedad manual sin aprobar que rige desde el {Fecha(x.FechaRige)}.", Texto(x.Id));
            foreach (var x in propias.Where(x => x.Estado == EstadoNovedad.Error).OrderBy(x => x.Id))
                Dato("novedad_con_error", SeveridadDato.Bloquea, "Hay una novedad sincronizada con error; corrija el origen y vuelva a sincronizar.", Texto(x.Id));
        }

        if (aumentos is not null) await SinAccionDeEscalaAsync(inst, fecha, insumos, salida, ct);
        return salida;
    }

    /// <summary>
    /// Inc 38 (§7.3): con la escala aprobada vigente a la fecha que no sea la inicial, cada nombramiento vigente (a la fecha y en la
    /// fecha de aplicación) sin acción de personal de esa escala es una Alerta: se calcula con el salario reconocido anterior.
    /// </summary>
    private async Task SinAccionDeEscalaAsync(long inst, DateOnly fecha, IReadOnlyList<NombramientoInsumo> insumos, List<DatoFaltante> salida,
        CancellationToken ct)
    {
        var vigente = await db.EscalasSalariales.AsNoTracking()
            .Where(e => e.InstitucionId == inst && e.Estado == EstadoEscala.Aprobada && e.FechaAplicacion != null && e.FechaAplicacion <= fecha)
            .OrderByDescending(e => e.FechaAplicacion)
            .Select(e => new { e.Id, e.Numero, e.EscalaBaseId })
            .FirstOrDefaultAsync(ct);
        if (vigente is not { EscalaBaseId: not null }) return;
        var porNombramiento = insumos.ToDictionary(n => n.NombramientoId);
        foreach (var (personaId, nombramientoId) in await aumentos!.SinAccionAsync(inst, vigente.Id, ct))
        {
            if (!porNombramiento.TryGetValue(nombramientoId, out var n)) continue;
            salida.Add(new DatoFaltante("sin_accion_de_escala", SeveridadDato.Alerta, personaId, n.Nombre,
                $"La persona no tiene acci\u00f3n de personal de la escala n\u00famero {vigente.Numero}.", Texto(nombramientoId)));
        }
    }

    /// <summary>Esquema que sugiere la categoria de la plaza (mismo criterio que EsquemaSugerido del detalle de la persona).</summary>
    private static EsquemaSalarial Sugerido(TipoCategoriaSalarial tipo) =>
        tipo == TipoCategoriaSalarial.Global ? EsquemaSalarial.Global : EsquemaSalarial.Compuesto;

    private async Task PlazaYEscalaAsync(long inst, DateOnly fecha, NombramientoInsumo n, Action<string, SeveridadDato, string, string?> dato,
        CancellationToken ct)
    {
        if (n.PlazaId is null)
        {
            dato("nombramiento_sin_plaza", SeveridadDato.Bloquea, "El nombramiento no tiene plaza asignada.", Texto(n.NombramientoId));
            return;
        }
        var plaza = n.NumeroPlaza ?? Texto(n.PlazaId.Value);
        if (!n.MontoDesdeHistorial)
            dato("plaza_sin_historial", SeveridadDato.Alerta, n.MontoBasePlaza is null
                    ? $"La plaza {plaza} no tiene movimientos con monto a la fecha ni monto registrado en la plaza."
                    : $"La plaza {plaza} no tiene movimientos con monto a la fecha; se tom\u00f3 el monto registrado en la plaza.",
                plaza);
        if (n.CategoriaSalarialId is not { } categoria)
        {
            dato("plaza_sin_categoria", SeveridadDato.Bloquea, $"La plaza {plaza} no tiene categor\u00eda salarial.", plaza);
            return;
        }
        var monto = await escala.MontoAprobadoAsync(inst, categoria, fecha, ct);
        if (monto is null)
            dato("escala_sin_monto", SeveridadDato.Alerta,
                "La categor\u00eda salarial de la plaza no tiene un monto aprobado en la escala; no se compar\u00f3 con la plaza.", Texto(categoria));
        else if (n.MontoBasePlaza is null)
            dato("diferencia_plaza_escala", SeveridadDato.Alerta,
                $"La plaza {plaza} no tiene monto registrado para comparar con la escala salarial; se usar\u00e1 la escala.", plaza);
        else if (n.MontoBasePlaza != monto.Monto)
            dato("diferencia_plaza_escala", SeveridadDato.Alerta,
                $"El monto de la plaza {plaza} no coincide con la escala salarial; se usar\u00e1 la escala.", plaza);
    }

    private static string Texto(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static string Fecha(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
