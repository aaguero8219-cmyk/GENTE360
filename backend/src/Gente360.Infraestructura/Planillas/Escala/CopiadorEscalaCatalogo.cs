using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas.Escala;

/// <summary>
/// Copia al catalogo de categorias salariales los montos de la escala aprobada vigente (Inc 32). Solo toca lo que difiere,
/// asi que correrlo dos veces no duplica bitacora. La bitacora lleva ids, codigo y numero, nunca montos.
/// </summary>
public sealed class CopiadorEscalaCatalogo(Gente360DbContext gente, PlanillasDbContext planillas, IBitacoraServicio bitacora)
{
    public async Task<int> CopiarVigenteAsync(long inst, DateOnly hoy, CancellationToken ct)
    {
        var escala = await EscalaSalarialAprobada.VigenteAsync(planillas, inst, hoy, ct);
        if (escala is null) return 0;
        var lineas = await planillas.LineasEscalaSalarial.AsNoTracking()
            .Where(l => l.InstitucionId == inst && l.EscalaId == escala.Id && l.RetiradaEn == null).ToListAsync(ct);
        if (lineas.Count == 0) return 0;

        var ids = lineas.Select(l => l.CategoriaSalarialId).ToList();
        var categorias = await gente.CategoriasSalariales.Where(c => c.InstitucionId == inst && ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var resolucion = "Escala " + escala.Numero;
        var cambiadas = new List<(long Id, string Codigo)>();
        foreach (var l in lineas)
        {
            if (!categorias.TryGetValue(l.CategoriaSalarialId, out var c)) continue;
            if (c.SalarioBase == l.MontoBase && c.MontoGlobal == l.MontoGlobal) continue;
            c.SalarioBase = l.MontoBase;
            c.MontoGlobal = l.MontoGlobal;
            c.ResolucionEscala = resolucion;
            cambiadas.Add((c.Id, c.CodigoCategoria));
        }
        if (cambiadas.Count == 0) return 0;
        await gente.SaveChangesAsync(ct);
        foreach (var (id, codigo) in cambiadas)
            await bitacora.Registrar("categoria_salarial_monto_por_escala", "categoria_salarial", id.ToString(),
                JsonSerializer.Serialize(new { categoriaId = id, codigo, escalaId = escala.Id, numero = escala.Numero }), ct);
        return cambiadas.Count;
    }
}
