using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Pluses;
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
        long PropuestoPor, DateTimeOffset PropuestoEn, string? MotivoRechazo, string? MotivoAnulacion = null);

    public sealed record CuentaDto(long Id, string Ultimos4, string Respaldo, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado,
        DateTimeOffset PropuestoEn, string? MotivoRechazo);

    /// <param name="Dependiente">Nombre segun el expediente; null si la persona ya no lo tiene registrado.</param>
    public sealed record CreditoDto(long Id, string Tipo, string? Dependiente, string Respaldo, DateOnly VigenteDesde, DateOnly? VigenteHasta,
        string Estado, DateTimeOffset PropuestoEn, string? MotivoRechazo);

    public static PerfilDto Mapear(PerfilPago x) => new(x.Id, x.Esquema.ToString(), x.Respaldo, x.VigenteDesde, x.VigenteHasta,
        x.Estado.ToString(), x.PropuestoPor, x.PropuestoEn, x.MotivoRechazo, x.MotivoAnulacion);

    public static CuentaDto Mapear(CuentaPago x) => new(x.Id, x.Ultimos4, x.Respaldo, x.VigenteDesde, x.VigenteHasta,
        x.Estado.ToString(), x.PropuestoEn, x.MotivoRechazo);

    public static CreditoDto Mapear(CreditoFiscal x, IEnumerable<DependienteFamiliar> dependientes) => new(x.Id, x.Tipo.ToString(),
        dependientes.FirstOrDefault(d => d.PersonaId == x.PersonaId
            && CreditoFiscal.NormalizarIdentificacion(d.NumeroIdentificacion) == x.DependienteIdentificacion)?.Nombre,
        x.Respaldo, x.VigenteDesde, x.VigenteHasta, x.Estado.ToString(), x.PropuestoEn, x.MotivoRechazo);

    /// <param name="Cantidad">Texto con punto decimal y dos decimales.</param>
    /// <param name="Monto">Texto con punto decimal; null = lo calcula la estructura salarial.</param>
    public sealed record ComponenteDto(long Id, long PlusId, string CodigoPlus, string TipoPlus, string Cantidad, string? Monto, string Respaldo,
        DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, string? MotivoRechazo);

    public static ComponenteDto Mapear(ComponentePersona x, PlusSalarial plus) => new(x.Id, x.PlusId, plus.Codigo, plus.Tipo.ToString(),
        Cifras(x.Cantidad), x.Monto is { } m ? Cifras(m) : null, x.Respaldo, x.VigenteDesde, x.VigenteHasta, x.Estado.ToString(), x.PropuestoPor,
        x.PropuestoEn, x.MotivoRechazo);

    /// <summary>Cantidad o monto como texto con punto decimal y dos decimales.</summary>
    public static string Cifras(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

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

    /// <summary>403 con el mismo cuerpo en insumos, componentes y novedades: { codigo, mensaje }.</summary>
    public static IResult Prohibido(string codigo, string mensaje) =>
        Results.Json(new { codigo, mensaje }, statusCode: StatusCodes.Status403Forbidden);

    public static bool Rige(InsumoPropuesto x, DateOnly fecha) => x.RigeEn(fecha);
}
