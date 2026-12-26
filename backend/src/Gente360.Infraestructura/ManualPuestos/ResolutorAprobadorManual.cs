using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.ManualPuestos;

/// <summary>
/// Resuelve el aprobador efectivo del Manual de Puestos. Regla: nadie se aprueba a si mismo ni aprueba una persona inactiva;
/// en esos casos cae a la jefatura directa (primer paso "Jefatura" de la cadena del aprobador configurado) que no sea el redactor.
/// </summary>
public sealed class ResolutorAprobadorManual(Gente360DbContext db, IResolutorCadenaAprobacion cadena) : IResolutorAprobadorManual
{
    public const string Tramite = "manual-puestos";

    public async Task<long?> ResolverAsync(long inst, long? redactorPersonaId, DateOnly fecha, CancellationToken ct)
    {
        var parametros = await db.ParametrosManualPuestos.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        if (parametros is null) return null;
        var configurada = parametros.PersonaAprobadoraId;
        var activa = await db.Personas.AsNoTracking()
            .AnyAsync(p => p.InstitucionId == inst && p.Id == configurada && p.Estado == EstadoPersona.Activo, ct);
        if (activa && configurada != redactorPersonaId) return configurada;

        var resuelta = await cadena.ResolverAsync(inst, Tramite, configurada, fecha, ct);
        var jefe = resuelta.Pasos.FirstOrDefault(p => p.Rol == "Jefatura" && p.PersonaEfectivaId is not null && p.PersonaEfectivaId != redactorPersonaId);
        return jefe?.PersonaEfectivaId;
    }
}
