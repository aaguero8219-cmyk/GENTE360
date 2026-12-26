using Gente360.Dominio.Constancias;

namespace Gente360.Api.Endpoints;

/// <summary>Piezas compartidas por los endpoints de constancias OFICIALES (autoservicio y RH, Inc 14).</summary>
internal static class ConstanciasOficialesComun
{
    /// <summary>Tipo del tramite que lleva la SolicitudFirma (liga el paquete de RUBRICA a la solicitud de constancia).</summary>
    public const string EntidadTipo = "constancia";

    public sealed record CrearPeticion(TipoConstancia Tipo);

    public sealed record RechazarPeticion(string? Motivo);

    /// <summary>Metadatos de una solicitud de constancia oficial (sin exponer ids internos de firma).</summary>
    public static object Dto(SolicitudConstanciaOficial s) => new
    {
        s.Id,
        s.PersonaId,
        tipo = s.Tipo.ToString(),
        estado = s.Estado.ToString(),
        s.FechaSolicitud,
        s.FechaFirma,
        tienePdfFirmado = s.DocumentoFirmadoId is not null,
        s.MotivoRechazo,
    };

    /// <summary>Fila de la bandeja de RH: el DTO de la solicitud mas el nombre del funcionario (join con Persona).</summary>
    public static object DtoBandeja(ItemBandejaConstanciaOficial item) => new
    {
        item.Solicitud.Id,
        item.Solicitud.PersonaId,
        tipo = item.Solicitud.Tipo.ToString(),
        estado = item.Solicitud.Estado.ToString(),
        item.Solicitud.FechaSolicitud,
        item.Solicitud.FechaFirma,
        tienePdfFirmado = item.Solicitud.DocumentoFirmadoId is not null,
        item.Solicitud.MotivoRechazo,
        item.Nombre,
    };

    /// <summary>Mensaje legible del motivo por el que no se pudo generar la constancia para firma.</summary>
    public static string MensajeFallo(MotivoFalloEmision? fallo) => fallo switch
    {
        MotivoFalloEmision.SinNombramientoVigente => "La persona no tiene un nombramiento vigente.",
        MotivoFalloEmision.SinSalario => "No se puede emitir la constancia salarial: la plaza del nombramiento no tiene salario base.",
        MotivoFalloEmision.PersonaInactiva => "La persona no est\u00e1 activa; no se puede emitir la constancia.",
        MotivoFalloEmision.SinPuntosCarrera => "La persona no tiene puntos de carrera profesional reconocidos; no se puede emitir la constancia.",
        MotivoFalloEmision.TipoNoSoportado => "Este tipo de constancia no se puede emitir por esta v\u00eda.",
        _ => "No se pudo generar la constancia.",
    };
}
