namespace Gente360.Dominio.Reportes;

/// <summary>Tipos de movimiento del historial de una persona. El orden desempata movimientos de la misma fecha.</summary>
public enum TipoMovimientoPersona
{
    Nombramiento, AccionPersonal, Cese, Vacaciones, Permiso, Incapacidad, HorasExtra, Atestado, Carrera, Anualidad, ActualizacionDatos,
}

/// <summary>Un movimiento. Fecha = cuando surte efecto. Nunca lleva diagnosticos, justificaciones ni montos.</summary>
public sealed record MovimientoPersona(TipoMovimientoPersona Tipo, DateOnly Fecha, string Descripcion, string? Detalle,
    DateOnly? Desde, DateOnly? Hasta, decimal? Cantidad, string? Unidad, string Estado, string? Referencia);

public sealed record ConteoMovimiento(TipoMovimientoPersona Tipo, string Texto, int Cantidad);

/// <summary>Conteos: por tipo dentro del rango de fechas, antes de filtrar por tipo.</summary>
public sealed record HistorialMovimientos(string Institucion, string Identificacion, string NombreCompleto, DateOnly Corte,
    DateOnly? Desde, DateOnly? Hasta, IReadOnlyList<ConteoMovimiento> Conteos, IReadOnlyList<MovimientoPersona> Movimientos);

public static class TextoMovimiento
{
    public static string De(TipoMovimientoPersona t) => t switch
    {
        TipoMovimientoPersona.Nombramiento => "Nombramientos",
        TipoMovimientoPersona.AccionPersonal => "Acciones de personal",
        TipoMovimientoPersona.Cese => "Ceses",
        TipoMovimientoPersona.Vacaciones => "Vacaciones",
        TipoMovimientoPersona.Permiso => "Permisos y licencias",
        TipoMovimientoPersona.Incapacidad => "Incapacidades",
        TipoMovimientoPersona.HorasExtra => "Horas extra",
        TipoMovimientoPersona.Atestado => "Atestados",
        TipoMovimientoPersona.Carrera => "Carrera profesional",
        TipoMovimientoPersona.Anualidad => "Anualidades",
        _ => "Actualizaciones de datos",
    };

    /// <summary>Nombre legible de los estados que no se leen bien tal como estan en el codigo.</summary>
    public static string Estado(string e) => e switch
    {
        "EnAprobacion" => "En aprobaci\u00f3n",
        "PendienteEnviar" => "Pendiente de enviar a firma",
        "EnFirma" => "En firma",
        "FirmadaPendienteAplicar" => "Firmada, pendiente de aplicar",
        "EnRevision" => "En revisi\u00f3n",
        "RequiereSubsanacion" => "Requiere subsanaci\u00f3n",
        "EnEstudio" => "En estudio",
        "Historico" => "Hist\u00f3rico",
        _ => e,
    };
}

public interface IHistorialMovimientosConsulta
{
    /// <summary><paramref name="visibles"/>: tipos que el lector puede ver; los demas no aparecen ni en los conteos. <paramref name="tipos"/> vacio = todos.</summary>
    Task<HistorialMovimientos?> ObtenerAsync(long inst, long personaId, IReadOnlySet<TipoMovimientoPersona> visibles,
        IReadOnlySet<TipoMovimientoPersona> tipos, DateOnly? desde, DateOnly? hasta, DateOnly corte, CancellationToken ct = default);
}

public interface IGeneradorHistorialMovimientos
{
    byte[] Xls(HistorialMovimientos h);
    byte[] Pdf(HistorialMovimientos h);
}
