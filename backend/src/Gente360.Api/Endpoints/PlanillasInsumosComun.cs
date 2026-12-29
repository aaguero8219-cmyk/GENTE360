using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>Piezas compartidas por las pantallas de planillas y el autoservicio de insumos (Inc 33).</summary>
public static class PlanillasInsumosComun
{
    /// <summary>
    /// Entidad de bitacora de los insumos: el id es el de la PERSONA (los avisos se resuelven desde ella). El detalle lleva
    /// solo ids: nunca cuentas, identificaciones ni montos.
    /// </summary>
    public const string Entidad = "persona_planilla";

    public const int MaxRespaldo = 300;

    public sealed record PerfilDto(long Id, string Esquema, string Respaldo, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado,
        long PropuestoPor, DateTimeOffset PropuestoEn, string? MotivoRechazo);

    public sealed record CuentaDto(long Id, string Ultimos4, string Respaldo, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado,
        DateTimeOffset PropuestoEn, string? MotivoRechazo);

    /// <param name="Dependiente">Nombre segun el expediente; null si la persona ya no lo tiene registrado.</param>
    public sealed record CreditoDto(long Id, string Tipo, string? Dependiente, string Respaldo, DateOnly VigenteDesde, DateOnly? VigenteHasta,
        string Estado, DateTimeOffset PropuestoEn, string? MotivoRechazo);

    public static PerfilDto Mapear(PerfilPago x) => new(x.Id, x.Esquema.ToString(), x.Respaldo, x.VigenteDesde, x.VigenteHasta,
        x.Estado.ToString(), x.PropuestoPor, x.PropuestoEn, x.MotivoRechazo);

    public static CuentaDto Mapear(CuentaPago x) => new(x.Id, x.Ultimos4, x.Respaldo, x.VigenteDesde, x.VigenteHasta,
        x.Estado.ToString(), x.PropuestoEn, x.MotivoRechazo);

    public static CreditoDto Mapear(CreditoFiscal x, IEnumerable<DependienteFamiliar> dependientes) => new(x.Id, x.Tipo.ToString(),
        dependientes.FirstOrDefault(d => d.PersonaId == x.PersonaId
            && CreditoFiscal.NormalizarIdentificacion(d.NumeroIdentificacion) == x.DependienteIdentificacion)?.Nombre,
        x.Respaldo, x.VigenteDesde, x.VigenteHasta, x.Estado.ToString(), x.PropuestoEn, x.MotivoRechazo);

    /// <summary>Dependientes ACTIVOS de estas personas.</summary>
    public static Task<List<DependienteFamiliar>> DependientesAsync(Gente360DbContext general, long inst, IReadOnlyCollection<long> personas, CancellationToken ct) =>
        general.DependientesFamiliares.AsNoTracking()
            .Where(d => d.InstitucionId == inst && d.Activo && personas.Contains(d.PersonaId)).ToListAsync(ct);

    /// <summary>
    /// Usuarios activos con acceso EFECTIVO a planilla.revisar: rol activo con el permiso, acceso confirmado, sin clave temporal
    /// y sin ser custodia. Misma regla que ResolutorDestinatarios y AutorizacionServicio.PuedeReservado.
    /// </summary>
    public static IQueryable<Usuario> Revisores(Gente360DbContext general, long inst) =>
        general.Usuarios.AsNoTracking().Where(u => u.InstitucionId == inst && u.Activo && !u.DebeCambiarClave
            && u.Roles.Any(r => r.Rol.Activo && r.Rol.Permisos.Any(p => p.Permiso.Recurso == RecursosReservados.Planilla && p.Permiso.Accion == "revisar"))
            && u.AccesosReservados.Any(a => a.InstitucionId == inst && a.Recurso == RecursosReservados.Planilla && a.Accion == "revisar"
                && a.Estado == EstadoAccesoReservado.Confirmado)
            && !u.CustodiasAcceso!.Any(c => c.InstitucionId == inst && c.Recurso == RecursosReservados.Planilla && c.RetiradoEn == null));

    public static string? ValidarRespaldo(string? valor, Dictionary<string, string[]> errores)
    {
        var r = valor?.Trim() ?? "";
        if (r.Length is > 0 and <= MaxRespaldo) return r;
        errores["respaldo"] = [$"Indique el documento que lo respalda (m\u00e1ximo {MaxRespaldo} caracteres)."];
        return null;
    }

    public static Task RegistrarAsync(IBitacoraServicio bitacora, string accion, InsumoPropuesto x, CancellationToken ct) =>
        bitacora.Registrar(accion, Entidad, x.PersonaId.ToString(CultureInfo.InvariantCulture), JsonSerializer.Serialize(new { insumo = x.Id }), ct);

    public static bool EsConflicto(DbUpdateException ex) => ex.InnerException is PostgresException
    {
        SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation or PostgresErrorCodes.CheckViolation,
    };

    public static IResult Error(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    public static bool Rige(InsumoPropuesto x, DateOnly fecha) =>
        x.Estado == EstadoPropuesta.Aprobado && x.VigenteDesde <= fecha && (x.VigenteHasta is null || fecha < x.VigenteHasta);
}
