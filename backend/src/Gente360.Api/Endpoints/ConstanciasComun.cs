using Gente360.Dominio.Constancias;
using Gente360.Dominio.Documentos;

namespace Gente360.Api.Endpoints;

/// <summary>Piezas compartidas por los endpoints de constancias (autoservicio y RH): DTO, mapeo de fallos y entrega del PDF.</summary>
internal static class ConstanciasComun
{
    public sealed record EmitirPeticion(TipoConstancia Tipo);

    public sealed record AnularPeticion(string? Motivo);

    /// <summary>Metadatos de una constancia: nunca el snapshot, la referencia al almacen ni el salario.</summary>
    public static object Dto(ConstanciaEmitida c) => new
    {
        c.Id, c.Numero, c.Codigo, tipo = c.Tipo.ToString(), estado = c.Estado.ToString(), c.FechaEmision,
    };

    /// <summary>Resultado de emitir: 200 con metadatos, o 409 con el motivo del fallo.</summary>
    public static IResult Resultado(EmisionConstancia r)
    {
        if (r.Constancia is { } c)
            return Results.Ok(new { c.Id, c.Numero, c.Codigo, tipo = c.Tipo.ToString(), c.FechaEmision });
        var mensaje = r.Fallo switch
        {
            MotivoFalloEmision.SinNombramientoVigente => "La persona no tiene un nombramiento vigente.",
            MotivoFalloEmision.SinSalario => "No se puede emitir la constancia salarial: la plaza del nombramiento no tiene salario base.",
            MotivoFalloEmision.PersonaInactiva => "La persona no est\u00e1 activa; no se puede emitir la constancia.",
            MotivoFalloEmision.SinPuntosCarrera => "La persona no tiene puntos de carrera profesional reconocidos; no se puede emitir la constancia.",
            MotivoFalloEmision.TipoNoSoportado => "Este tipo de constancia no se puede emitir por esta v\u00eda.",
            _ => "No se pudo emitir la constancia.",
        };
        return Results.Conflict(new { error = mensaje, motivo = r.Fallo?.ToString() });
    }

    public static async Task<IResult> Pdf(ConstanciaEmitida c, IAlmacenObjetos almacen, CancellationToken ct)
    {
        Stream contenido;
        try { contenido = await almacen.AbrirAsync(c.ReferenciaObjeto, ct); }
        catch (FileNotFoundException) { return Results.NotFound(); }
        return Results.File(contenido, "application/pdf", fileDownloadName: c.Numero + ".pdf");
    }
}
