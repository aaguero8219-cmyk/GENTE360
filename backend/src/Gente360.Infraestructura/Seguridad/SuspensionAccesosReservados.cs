using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>
/// Mutacion compartida de la suspension de accesos reservados: pasa de Confirmado a Suspendido (con el motivo recortado)
/// las filas de los usuarios indicados. Solo cambia estado y motivo con un SaveChanges sobre el contexto recibido: NO abre
/// transacciones y NO escribe bitacora. Asi sirve igual fuera de transaccion (CustodiaAccesos, que registra la bitacora
/// al terminar) que dentro de una transaccion ajena (activacion del modulo, que registra la bitacora despues del commit).
/// Quien la llama es responsable de registrar la bitacora sin ninguna transaccion abierta.
/// </summary>
public static class SuspensionAccesosReservados
{
    public const int LargoMaximoMotivo = 500;

    /// <summary>Recorta el motivo a lo que admite la columna (sin espacios en los extremos).</summary>
    public static string RecortarMotivo(string? motivo)
    {
        motivo = (motivo ?? "").Trim();
        return motivo.Length <= LargoMaximoMotivo ? motivo : motivo[..LargoMaximoMotivo];
    }

    /// <summary>
    /// Suspende las filas Confirmado de los usuarios en la institucion (recurso/accion null = todos). Las filas ya
    /// suspendidas no se tocan. Devuelve las filas suspendidas (con el motivo ya recortado) para registrarlas despues.
    /// </summary>
    public static async Task<IReadOnlyList<AccesoReservado>> SuspenderConfirmadosAsync(Gente360DbContext db, long inst,
        IReadOnlyCollection<long> usuarioIds, string? recurso, string? accion, string motivo, CancellationToken ct)
    {
        if (usuarioIds.Count == 0) return [];
        motivo = RecortarMotivo(motivo);
        var ids = usuarioIds.ToArray();
        var filas = await db.AccesosReservados
            .Where(a => a.InstitucionId == inst && ids.Contains(a.UsuarioId) && a.Estado == EstadoAccesoReservado.Confirmado
                && (recurso == null || a.Recurso == recurso) && (accion == null || a.Accion == accion))
            .ToListAsync(ct);
        if (filas.Count == 0) return [];
        foreach (var f in filas)
        {
            f.Estado = EstadoAccesoReservado.Suspendido;
            f.MotivoSuspension = motivo;
        }
        await db.SaveChangesAsync(ct);
        return filas;
    }
}
