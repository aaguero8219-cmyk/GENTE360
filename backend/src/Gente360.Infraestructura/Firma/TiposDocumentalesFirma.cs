using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Firma;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Firma;

/// <summary>
/// Tipos documentales en que se archiva el PDF firmado por RUBRICA, uno por <see cref="TipoFirma"/>. Se SIEMBRAN de
/// forma idempotente y por institucion: la semilla los crea para la institucion demo, y el callback los asegura para
/// cualquier institucion la primera vez que archiva (instituciones nuevas no pasan por la semilla). Codigos en ASCII.
/// </summary>
public static class TiposDocumentalesFirma
{
    public const string ConstanciaFirmada = "constancia-firmada";
    public const string ResolucionAccionFirmada = "resolucion-accion-firmada";
    public const string ManualPuestoFirmado = "manual-puesto-firmado";
    public const string ResolucionCarreraFirmada = "resolucion-carrera-firmada";
    public const string ResolucionAccionSalarialFirmada = "resolucion-accion-salarial-firmada";

    public static string Codigo(TipoFirma tipo) => tipo switch
    {
        TipoFirma.ConstanciaOficial => ConstanciaFirmada,
        TipoFirma.ResolucionAccion => ResolucionAccionFirmada,
        TipoFirma.ManualPuesto => ManualPuestoFirmado,
        TipoFirma.ResolucionCarrera => ResolucionCarreraFirmada,
        TipoFirma.ResolucionAccionSalarial => ResolucionAccionSalarialFirmada,
        _ => throw new ArgumentOutOfRangeException(nameof(tipo), tipo, "Tipo de firma sin tipo documental."),
    };

    private static string Nombre(string codigo) => codigo switch
    {
        ConstanciaFirmada => "Constancia oficial firmada",
        ResolucionAccionFirmada => "Resoluci\u00f3n de acci\u00f3n de personal firmada",
        ManualPuestoFirmado => "Manual de Puestos firmado",
        ResolucionCarreraFirmada => "Resoluci\u00f3n de carrera profesional",
        ResolucionAccionSalarialFirmada => "Resoluci\u00f3n salarial de acci\u00f3n de personal firmada",
        _ => codigo,
    };

    /// <summary>Asegura (idempotente) el tipo documental del <paramref name="tipo"/> en la institucion y devuelve su id.
    /// Requiere que el contexto de institucion ya este fijado (RLS). No escribe bitacora: es catalogo de sistema.</summary>
    public static async Task<long> AsegurarAsync(Gente360DbContext db, long inst, TipoFirma tipo, CancellationToken ct = default)
    {
        var codigo = Codigo(tipo);
        var existente = await db.TiposDocumentales
            .FirstOrDefaultAsync(t => t.InstitucionId == inst && t.Codigo == codigo, ct);
        if (existente is not null)
        {
            if (!existente.Activo) { existente.Activo = true; await db.SaveChangesAsync(ct); }
            return existente.Id;
        }
        var nuevo = new TipoDocumental { InstitucionId = inst, Codigo = codigo, Nombre = Nombre(codigo), Activo = true };
        db.TiposDocumentales.Add(nuevo);
        await db.SaveChangesAsync(ct);
        return nuevo.Id;
    }

    /// <summary>Asegura AMBOS tipos documentales de firma en una institucion (para la semilla).</summary>
    public static async Task SembrarAsync(Gente360DbContext db, long inst, CancellationToken ct = default)
    {
        await AsegurarAsync(db, inst, TipoFirma.ConstanciaOficial, ct);
        await AsegurarAsync(db, inst, TipoFirma.ResolucionAccion, ct);
    }
}
