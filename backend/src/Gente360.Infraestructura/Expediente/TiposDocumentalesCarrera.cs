using Gente360.Dominio.Catalogos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

/// <summary>
/// Tipos documentales de la carrera profesional (Inc 27). Se ASEGURAN en tiempo de ejecucion (idempotente, por institucion),
/// siguiendo el patron de <see cref="TiposDocumentalesPersona"/>.
/// </summary>
public static class TiposDocumentalesCarrera
{
    public const string ComprobantePago = "comprobante-pago";
    public const string CertificadoAtestado = "certificado-atestado";

    /// <summary>Asegura (idempotente) el tipo documental del certificado o titulo que respalda un atestado y devuelve su id.</summary>
    public static Task<long> AsegurarCertificadoAsync(Gente360DbContext db, long inst, CancellationToken ct = default) =>
        AsegurarAsync(db, inst, CertificadoAtestado, "Certificado o t\u00edtulo", ct);

    /// <summary>Asegura (idempotente) el tipo documental del comprobante de pago de un curso y devuelve su id.
    /// Requiere que el contexto de institucion ya este fijado (RLS).</summary>
    public static Task<long> AsegurarComprobantePagoAsync(Gente360DbContext db, long inst, CancellationToken ct = default) =>
        AsegurarAsync(db, inst, ComprobantePago, "Comprobante de pago", ct);

    private static async Task<long> AsegurarAsync(Gente360DbContext db, long inst, string codigo, string nombre, CancellationToken ct)
    {
        var existente = await db.TiposDocumentales
            .FirstOrDefaultAsync(t => t.InstitucionId == inst && t.Codigo == codigo, ct);
        if (existente is not null)
        {
            if (!existente.Activo) { existente.Activo = true; await db.SaveChangesAsync(ct); }
            return existente.Id;
        }
        var nuevo = new TipoDocumental { InstitucionId = inst, Codigo = codigo, Nombre = nombre, Activo = true };
        db.TiposDocumentales.Add(nuevo);
        await db.SaveChangesAsync(ct);
        return nuevo.Id;
    }
}
