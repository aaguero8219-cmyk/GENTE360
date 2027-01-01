using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas.Escala;

/// <summary>
/// Salario base reconocido de un nombramiento a una fecha (Inc 38, §7.1). Solo lectura. Primero lee Gente 360 (nombramientos y
/// plazas de la persona), despues planillas: (1) la fila aplicada y no anulada de <c>planilla.salario_reconocido</c> de la persona en
/// la categoria con mayor <c>rige_desde</c> dentro de [inicio de la permanencia, fecha]; si no hay, (2) la escala de partida: la
/// vigente a max(inicio, primera aplicacion). Desde el fin de la permanencia (cambio de categoria posterior) devuelve null: el
/// tramo ganado de una fila aplicada es [rige_desde, cambio) sin columna de fin (decision 2026-12-31). La categoria es la de la
/// plaza del nombramiento (misma fuente que <see cref="FuenteInsumosGente360"/>). Todo filtrado por institucion ademas de la RLS.
/// </summary>
public sealed class SalarioReconocidoLector(Gente360DbContext db, PlanillasDbContext planillas, ILineasEscala lineas) : ISalarioReconocido
{
    public async Task<SalarioBase?> BaseAsync(long institucionId, long nombramientoId, DateOnly fecha, CancellationToken ct)
    {
        var inst = institucionId;
        var nombramiento = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.Id == nombramientoId)
            .Select(n => new { n.PersonaId, n.PlazaId })
            .FirstOrDefaultAsync(ct);
        if (nombramiento?.PlazaId is null) return null;
        var persona = nombramiento.PersonaId;

        var tramos = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.PersonaId == persona)
            .GroupJoin(db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst), n => n.PlazaId, p => (long?)p.Id, (n, ps) => new { n, ps })
            .SelectMany(x => x.ps.DefaultIfEmpty(), (x, p) => new TramoNombramiento(x.n.Id, x.n.VigenciaDesde, x.n.VigenciaHasta,
                p == null ? null : p.CategoriaSalarialId))
            .ToListAsync(ct);
        var categoria = tramos.FirstOrDefault(t => t.Id == nombramientoId)?.CategoriaSalarialId;
        if (categoria is not { } cat) return null;
        if (PermanenciaCategoria.Inicio(tramos, nombramientoId) is not { } inicio || fecha < inicio) return null;
        // Decision del usuario (2026-12-31), tramo ganado: desde el fin de la permanencia (cambio de categoria o hueco) este
        // nombramiento ya no da base; la da el nombramiento de la categoria nueva. Asi una fila aplicada cuenta solo en
        // [rige_desde, dia del cambio) aunque nunca se anule.
        if (PermanenciaCategoria.Fin(tramos, nombramientoId) is { } fin && fecha >= fin) return null;

        // Regla 1: accion aplicada en esta permanencia (quien vuelve a la categoria parte de nuevo: rige_desde >= inicio).
        // Con varias filas aplicadas gana la de mayor rige_desde y, en empate, la de mayor id (la ultima escrita).
        var fila = await planillas.SalariosReconocidos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && r.PersonaId == persona && r.CategoriaSalarialId == cat
                && r.AplicadoEn != null && r.AnuladoEn == null && r.RigeDesde >= inicio && r.RigeDesde <= fecha)
            .OrderByDescending(r => r.RigeDesde).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct);
        if (fila is not null)
        {
            // La FK compuesta garantiza la escala; si aun asi no se ve (dato inesperado), no hay base confiable: null, sin lanzar.
            var numero = await planillas.EscalasSalariales.AsNoTracking()
                .Where(e => e.InstitucionId == inst && e.Id == fila.EscalaId)
                .Select(e => (int?)e.Numero)
                .FirstOrDefaultAsync(ct);
            return numero is { } n
                ? new SalarioBase(fila.MontoNuevo, fila.EsquemaNuevo, OrigenSalarioReconocido.Accion, fila.EscalaId, n, fila.RigeDesde, cat)
                : null;
        }

        // Regla 2: escala de partida, vigente a max(inicio, A1).
        if (await lineas.PrimeraAplicacionAsync(inst, ct) is not { } a1) return null;
        var partida = inicio > a1 ? inicio : a1;
        var linea = await lineas.VigenteAsync(inst, cat, partida, ct);
        if (linea is null) return null;

        var perfil = await planillas.PerfilesPago.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.PersonaId == persona && p.Estado == EstadoPropuesta.Aprobado
                && p.VigenteDesde <= fecha && (p.VigenteHasta == null || fecha < p.VigenteHasta))
            .OrderByDescending(p => p.VigenteDesde).ThenByDescending(p => p.Id)
            .Select(p => (EsquemaSalarial?)p.Esquema)
            .FirstOrDefaultAsync(ct);
        var esquema = perfil ?? (linea.Tipo == TipoCategoriaSalarial.Global ? EsquemaSalarial.Global : EsquemaSalarial.Compuesto);
        var monto = esquema == EsquemaSalarial.Global ? linea.MontoGlobal : linea.MontoBase;
        return monto is { } mto
            ? new SalarioBase(mto, esquema, OrigenSalarioReconocido.EscalaDePartida, linea.EscalaId, linea.EscalaNumero, partida, cat)
            : null;
    }
}
