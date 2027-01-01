using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Como estan en planilla las anualidades aprobadas de una persona.</summary>
public enum SituacionPago { ModuloInactivo, SinPlus, VariosPluses, SinAnualidades, AlDia, PorRevisar, PropuestaDistinta, SalarioGlobal, PorEnviar, PorCerrar }

public sealed record PagoAnualidades(string Situacion, int Aprobadas, decimal? EnPlanilla, DateOnly? Desde);

/// <summary>
/// Lleva a planilla el total de anualidades aprobadas (propias y reconocidas) como componente de la persona (Inc 40): el plus de
/// tipo Anios con concepto de pago, uno solo por institucion. Nunca paga directo: propone, y lo aprueba otra persona en "Por
/// revisar". El monto lo calcula la estructura salarial. Si algo impide proponer, la situacion lo dice y se puede reintentar.
/// </summary>
public sealed class AnualidadesPlanilla(Gente360DbContext general, PlanillasDbContext planilla, IReconocimientoAnualidadRepositorio anualidades,
    IBitacoraServicio bitacora, IReloj dia, TimeProvider reloj)
{
    /// <summary>Marca del respaldo: al aprobar un componente con ella, el anterior del mismo plus se cierra solo.</summary>
    public const string Prefijo = "Anualidades del expediente: ";

    private sealed record Plan(PagoAnualidades Estado, long PlusId, long ConceptoId, DateOnly Desde, string Respaldo);

    public async Task<PagoAnualidades> ConsultarAsync(long inst, long personaId, CancellationToken ct) => (await PlanearAsync(inst, personaId, ct)).Estado;

    /// <summary>Propone lo que falte. Idempotente: si ya esta al dia o hay una propuesta pendiente, no hace nada.</summary>
    public async Task<PagoAnualidades> EnviarAsync(long inst, long personaId, long actor, CancellationToken ct)
    {
        var p = await PlanearAsync(inst, personaId, ct);
        if (p.Estado.Situacion != nameof(SituacionPago.PorEnviar)) return p.Estado;
        var ahora = reloj.GetUtcNow();
        var x = new ComponentePersona
        {
            InstitucionId = inst, PersonaId = personaId, PlusId = p.PlusId, Cantidad = p.Estado.Aprobadas, Respaldo = p.Respaldo,
            VigenteDesde = p.Desde, PropuestoPor = actor, PropuestoEn = ahora.AddTicks(-(ahora.Ticks % 10)),
        };
        planilla.ComponentesPersona.Add(x);
        try { await planilla.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PlanillasInsumosComun.EsConflicto(ex))
        {
            // Otro envio simultaneo ya la propuso: se informa lo que quedo.
            planilla.ChangeTracker.Clear();
            return await ConsultarAsync(inst, personaId, ct);
        }
        await PlanillasInsumosComun.RegistrarAsync(bitacora, "planilla_componente_propuesta", x, ct);
        return p.Estado with { Situacion = nameof(SituacionPago.PorRevisar), Desde = p.Desde };
    }

    private async Task<Plan> PlanearAsync(long inst, long personaId, CancellationToken ct)
    {
        var modulos = await general.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ct);
        var aprobados = (await anualidades.ListarAsync(inst, personaId, ct)).Where(r => r.Estado == EstadoAnualidad.Aprobado).OrderBy(r => r.Rige).ToList();
        var total = aprobados.Sum(r => r.Cantidad);
        static Plan Solo(SituacionPago s, int total, decimal? enPlanilla = null, DateOnly? desde = null) =>
            new(new PagoAnualidades(s.ToString(), total, enPlanilla, desde), 0, 0, default, "");
        if (!ModulosInstitucion.Activo(modulos ?? "[]", ModulosInstitucion.Planillas)) return Solo(SituacionPago.ModuloInactivo, total);

        var pluses = await planilla.Pluses.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Activo && p.Tipo == TipoPlus.Anios && p.ConceptoId != null).ToListAsync(ct);
        if (pluses.Count != 1) return Solo(pluses.Count == 0 ? SituacionPago.SinPlus : SituacionPago.VariosPluses, total);
        var plus = pluses[0];
        var componentes = await planilla.ComponentesPersona.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.PersonaId == personaId && c.PlusId == plus.Id
                && (c.Estado == EstadoPropuesta.Propuesto || (c.Estado == EstadoPropuesta.Aprobado && c.VigenteHasta == null))).ToListAsync(ct);
        var abierto = componentes.FirstOrDefault(c => c.Estado == EstadoPropuesta.Aprobado);
        var pendiente = componentes.FirstOrDefault(c => c.Estado == EstadoPropuesta.Propuesto);

        if (pendiente is not null)
            return Solo(pendiente.Cantidad == total ? SituacionPago.PorRevisar : SituacionPago.PropuestaDistinta, total, abierto?.Cantidad, pendiente.VigenteDesde);
        if (total == 0) return Solo(abierto is null ? SituacionPago.SinAnualidades : SituacionPago.PorCerrar, 0, abierto?.Cantidad, abierto?.VigenteDesde);
        if (abierto?.Cantidad == total) return Solo(SituacionPago.AlDia, total, total, abierto.VigenteDesde);

        // Sube: desde que rige la ultima aprobada. Baja (se anulo alguna): desde hoy; lo ya pagado lo corrige planilla.
        var desde = abierto is not null && abierto.Cantidad > total ? dia.HoyCR() : aprobados[^1].Rige;
        if (abierto is not null && desde <= abierto.VigenteDesde) desde = abierto.VigenteDesde.AddDays(1);
        if (await ReglaSalarioGlobal.ChocaConGlobalAsync(planilla, inst, personaId, plus.ConceptoId!.Value, desde, null, ct))
            return Solo(SituacionPago.SalarioGlobal, total, abierto?.Cantidad);
        var respaldo = Prefijo + string.Join(", ", aprobados.Select(r => r.Resolucion).Distinct());
        if (respaldo.Length > PlanillasInsumosComun.MaxRespaldo) respaldo = respaldo[..(PlanillasInsumosComun.MaxRespaldo - 3)] + "...";
        return new Plan(new PagoAnualidades(nameof(SituacionPago.PorEnviar), total, abierto?.Cantidad, desde), plus.Id, plus.ConceptoId.Value, desde, respaldo);
    }
}
