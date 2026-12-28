using Gente360.Dominio.Documentos;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Pruebas.Carrera;

/// <summary>Siembra el comprobante de pago de un curso en las pruebas que ya siembran el curso directamente.</summary>
internal static class ComprobantePruebas
{
    public static async Task SembrarAsync(Gente360DbContext db, long inst, long personaId, long cursoId)
    {
        var tipo = await TiposDocumentalesCarrera.AsegurarComprobantePagoAsync(db, inst);
        db.Documentos.Add(new Documento
        {
            InstitucionId = inst, PersonaId = personaId, TipoDocumentalId = tipo, Nombre = "comprobante.pdf", HuellaSha256 = new string('a', 64), ReferenciaObjeto = "prueba/" + Guid.NewGuid().ToString("N"),
            TamanoBytes = 1, EntidadTipo = "capacitaciones", EntidadId = cursoId, Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }
}
