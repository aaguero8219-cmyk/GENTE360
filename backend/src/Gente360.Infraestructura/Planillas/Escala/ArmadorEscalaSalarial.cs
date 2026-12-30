using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas.Escala;

/// <summary>Error de regla de negocio de la escala salarial (el endpoint lo responde como 409 con codigo y mensaje).</summary>
public sealed class ReglaEscalaException(string codigo, string mensaje) : Exception(mensaje)
{
    public string Codigo { get; } = codigo;
}

/// <summary>Datos de encabezado con que se arma o se cambia una escala en borrador.</summary>
public sealed record ArmadoEscala(DateOnly? FechaAplicacion, bool AplicaSalarioGlobal, TipoAumento? TipoProfesional, decimal? ValorProfesional,
    TipoAumento? TipoNoProfesional, decimal? ValorNoProfesional, string? Resolucion, string? Observacion);

/// <summary>
/// Arma escalas salariales (Inc 32, spec 5.2 reglas 2, 3, 4, 8, 9, 11): la primera copia el catalogo; las siguientes parten de la
/// ultima aprobada (mayor fecha_aplicacion) y aplican el aumento profesional / no profesional. Una sola escala abierta por
/// institucion, serializada con un candado asesor de transaccion.
/// </summary>
public class ArmadorEscalaSalarial(Gente360DbContext general, PlanillasDbContext planillas, IReloj reloj)
{
    public static decimal AplicarAumento(decimal anterior, TipoAumento? tipo, decimal? valor)
    {
        if (tipo is null || valor is null) return anterior;
        var r = tipo == TipoAumento.Porcentaje ? anterior * (1 + valor.Value / 100m) : anterior + valor.Value;
        return Math.Round(r, 2, MidpointRounding.AwayFromZero);
    }

    public async Task<EscalaSalarial> ArmarAsync(long inst, ArmadoEscala datos, long actor, CancellationToken ct)
    {
        // Gente 360 se lee antes de abrir la transaccion de planilla (una conexion a la vez).
        var categorias = await CategoriasQueEntran(inst, datos.FechaAplicacion ?? reloj.HoyCR(), ct);
        var propia = planillas.Database.CurrentTransaction is null;
        var tx = propia ? await planillas.Database.BeginTransactionAsync(ct) : null;
        try
        {
            await Bloquear(inst, ct);
            if (await planillas.EscalasSalariales.AnyAsync(x => x.InstitucionId == inst && (x.Estado == EstadoEscala.Borrador || x.Estado == EstadoEscala.PorAprobar), ct))
                throw new ReglaEscalaException("escala_abierta", "Ya existe una escala abierta (en borrador o por aprobar). Resu\u00e9lvala o an\u00falela antes de armar otra.");

            var baseEscala = await planillas.EscalasSalariales.AsNoTracking()
                .Where(x => x.InstitucionId == inst && x.Estado == EstadoEscala.Aprobada)
                .OrderByDescending(x => x.FechaAplicacion).FirstOrDefaultAsync(ct);
            Validar(datos, baseEscala is not null);

            var max = await planillas.EscalasSalariales.Where(x => x.InstitucionId == inst).Select(x => (int?)x.Numero).MaxAsync(ct) ?? 0;
            var escala = new EscalaSalarial
            {
                InstitucionId = inst, Numero = max + 1, Estado = EstadoEscala.Borrador, EscalaBaseId = baseEscala?.Id,
                CreadaPor = actor, CreadaEn = DateTimeOffset.UtcNow,
            };
            Copiar(escala, datos);
            planillas.EscalasSalariales.Add(escala);
            await planillas.SaveChangesAsync(ct);

            var lineasBase = baseEscala is null
                ? new Dictionary<long, EscalaSalarialLinea>()
                : await planillas.LineasEscalaSalarial.AsNoTracking().Where(x => x.EscalaId == baseEscala.Id && x.RetiradaEn == null).ToDictionaryAsync(x => x.CategoriaSalarialId, ct);
            foreach (var c in categorias)
            {
                lineasBase.TryGetValue(c.Id, out var lb);
                var linea = new EscalaSalarialLinea
                {
                    InstitucionId = inst, EscalaId = escala.Id, CategoriaSalarialId = c.Id, Profesional = c.Profesional, Tipo = c.Tipo,
                    MontoBaseAnterior = lb is not null ? lb.MontoBase : c.SalarioBase,
                    MontoGlobalAnterior = c.Tipo == TipoCategoriaSalarial.Global ? (lb is not null ? lb.MontoGlobal : c.MontoGlobal) : null,
                };
                Recalcular(linea, escala);
                planillas.LineasEscalaSalarial.Add(linea);
            }
            await planillas.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return escala;
        }
        finally { if (tx is not null) await tx.DisposeAsync(); }
    }

    public async Task ActualizarEncabezadoAsync(EscalaSalarial escala, ArmadoEscala datos, CancellationToken ct)
    {
        // Gente 360 se lee antes de abrir la transaccion de planilla (una conexion a la vez).
        var categorias = await CategoriasQueEntran(escala.InstitucionId, datos.FechaAplicacion ?? reloj.HoyCR(), ct);
        var propia = planillas.Database.CurrentTransaction is null;
        var tx = propia ? await planillas.Database.BeginTransactionAsync(ct) : null;
        try
        {
            await Bloquear(escala.InstitucionId, ct);
            var e = await planillas.EscalasSalariales.AsTracking().FirstAsync(x => x.Id == escala.Id, ct);
            if (e.Estado != EstadoEscala.Borrador)
                throw new ReglaEscalaException("escala_no_borrador", "Solo se puede modificar una escala en borrador.");
            Validar(datos, e.EscalaBaseId is not null);
            Copiar(e, datos);

            var lineas = await planillas.LineasEscalaSalarial.AsTracking().Where(x => x.EscalaId == e.Id).ToListAsync(ct);
            var entran = categorias.ToDictionary(c => c.Id);
            // Sin DELETE para la app: la categoria que deja de entrar se retira (se conserva la fila) y, si vuelve a entrar,
            // se reactiva la MISMA fila (se descarta su ajuste a mano y se recalcula).
            var ahora = DateTimeOffset.UtcNow;
            foreach (var l in lineas)
            {
                if (!entran.TryGetValue(l.CategoriaSalarialId, out var cat))
                {
                    l.RetiradaEn ??= ahora;
                    continue;
                }
                if (l.RetiradaEn is not null)
                {
                    l.RetiradaEn = null;
                    l.AjustadaAMano = false;
                    l.Profesional = cat.Profesional;
                    l.Tipo = cat.Tipo;
                    if (cat.Tipo != TipoCategoriaSalarial.Global) l.MontoGlobalAnterior = null;
                }
                if (!l.AjustadaAMano) Recalcular(l, e);
            }

            var existentes = lineas.Select(l => l.CategoriaSalarialId).ToHashSet();
            var nuevas = entran.Values.Where(c => !existentes.Contains(c.Id)).ToList();
            if (nuevas.Count > 0)
            {
                var lineasBase = e.EscalaBaseId is null
                    ? new Dictionary<long, EscalaSalarialLinea>()
                    : await planillas.LineasEscalaSalarial.AsNoTracking().Where(x => x.EscalaId == e.EscalaBaseId && x.RetiradaEn == null).ToDictionaryAsync(x => x.CategoriaSalarialId, ct);
                foreach (var c in nuevas)
                {
                    lineasBase.TryGetValue(c.Id, out var lb);
                    var linea = new EscalaSalarialLinea
                    {
                        InstitucionId = e.InstitucionId, EscalaId = e.Id, CategoriaSalarialId = c.Id, Profesional = c.Profesional, Tipo = c.Tipo,
                        MontoBaseAnterior = lb is not null ? lb.MontoBase : c.SalarioBase,
                        MontoGlobalAnterior = c.Tipo == TipoCategoriaSalarial.Global ? (lb is not null ? lb.MontoGlobal : c.MontoGlobal) : null,
                    };
                    Recalcular(linea, e);
                    planillas.LineasEscalaSalarial.Add(linea);
                }
            }
            await planillas.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            escala.FechaAplicacion = e.FechaAplicacion;
            escala.AplicaSalarioGlobal = e.AplicaSalarioGlobal;
            escala.TipoAumentoProfesional = e.TipoAumentoProfesional;
            escala.ValorAumentoProfesional = e.ValorAumentoProfesional;
            escala.TipoAumentoNoProfesional = e.TipoAumentoNoProfesional;
            escala.ValorAumentoNoProfesional = e.ValorAumentoNoProfesional;
            escala.Resolucion = e.Resolucion;
            escala.Observacion = e.Observacion;
        }
        finally { if (tx is not null) await tx.DisposeAsync(); }
    }

    private Task Bloquear(long inst, CancellationToken ct) =>
        planillas.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('planilla.escala_salarial.armar', {inst}))", ct);

    private static void Validar(ArmadoEscala d, bool hayBase)
    {
        if (d.ValorProfesional < 0 || d.ValorNoProfesional < 0)
            throw new ReglaEscalaException("aumento_negativo", "Los aumentos no pueden ser negativos.");
        if (hayBase && d.AplicaSalarioGlobal && (d.ValorProfesional is null or 0 || d.ValorNoProfesional is null or 0))
            throw new ReglaEscalaException("aumento_cero_con_global", "Si la escala aplica al salario global, ambos aumentos deben ser mayores que cero.");
    }

    private static void Copiar(EscalaSalarial e, ArmadoEscala d)
    {
        e.FechaAplicacion = d.FechaAplicacion;
        e.AplicaSalarioGlobal = d.AplicaSalarioGlobal;
        e.TipoAumentoProfesional = d.TipoProfesional;
        e.ValorAumentoProfesional = d.ValorProfesional;
        e.TipoAumentoNoProfesional = d.TipoNoProfesional;
        e.ValorAumentoNoProfesional = d.ValorNoProfesional;
        e.Resolucion = d.Resolucion;
        e.Observacion = d.Observacion;
    }

    private async Task<List<CategoriaSalarial>> CategoriasQueEntran(long inst, DateOnly fecha, CancellationToken ct) =>
        await general.CategoriasSalariales.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.Activo && (c.VigenteHasta == null || c.VigenteHasta >= fecha))
            .OrderBy(c => c.CodigoCategoria).ToListAsync(ct);

    private static void Recalcular(EscalaSalarialLinea l, EscalaSalarial e)
    {
        var tipo = l.Profesional ? e.TipoAumentoProfesional : e.TipoAumentoNoProfesional;
        var valor = l.Profesional ? e.ValorAumentoProfesional : e.ValorAumentoNoProfesional;
        l.MontoBase = l.MontoBaseAnterior is null ? null : AplicarAumento(l.MontoBaseAnterior.Value, tipo, valor);
        l.MontoGlobal = l.Tipo == TipoCategoriaSalarial.Global && l.MontoGlobalAnterior is not null
            ? AplicarAumento(l.MontoGlobalAnterior.Value, tipo, valor) : null;
    }
}
