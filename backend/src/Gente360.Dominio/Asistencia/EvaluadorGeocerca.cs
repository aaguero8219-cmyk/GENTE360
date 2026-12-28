namespace Gente360.Dominio.Asistencia;

/// <summary>Evalua si una ubicacion cae dentro del radio de un sitio de trabajo (distancia Haversine).</summary>
public static class EvaluadorGeocerca
{
    private const double RadioTierraMetros = 6_371_000;

    public static double DistanciaMetros(double lat1, double lng1, double lat2, double lng2)
    {
        static double Rad(double g) => g * Math.PI / 180.0;
        var dLat = Rad(lat2 - lat1);
        var dLng = Rad(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return RadioTierraMetros * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    /// <summary>null si falta la ubicacion o el sitio; si no, true cuando la distancia no excede el radio.</summary>
    public static bool? DentroDelSitio(double? lat, double? lng, SitioTrabajo? sitio)
    {
        if (lat is null || lng is null || sitio is null) return null;
        return DistanciaMetros(lat.Value, lng.Value, sitio.Latitud, sitio.Longitud) <= sitio.RadioMetros;
    }
}
