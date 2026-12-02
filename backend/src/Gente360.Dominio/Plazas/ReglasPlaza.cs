namespace Gente360.Dominio.Plazas;

public enum ResultadoReglaPlaza { Ok, PlazaEliminada, RequiereVacante, YaCongelada, NoCongelada }

/// <summary>Validador puro de movimientos de plaza.</summary>
public static class ReglasPlaza
{
    public static ResultadoReglaPlaza PuedeMover(TipoMovimientoPlaza tipo, EstadoPlaza estadoActual, bool ocupadaVigente)
    {
        if (estadoActual == EstadoPlaza.Eliminada) return ResultadoReglaPlaza.PlazaEliminada;

        switch (tipo)
        {
            case TipoMovimientoPlaza.Traslado:
            case TipoMovimientoPlaza.Reclasificacion:
            case TipoMovimientoPlaza.Eliminacion:
                return ocupadaVigente ? ResultadoReglaPlaza.RequiereVacante : ResultadoReglaPlaza.Ok;
            case TipoMovimientoPlaza.Congelamiento:
                return estadoActual == EstadoPlaza.Congelada ? ResultadoReglaPlaza.YaCongelada : ResultadoReglaPlaza.Ok;
            case TipoMovimientoPlaza.Reactivacion:
                return estadoActual == EstadoPlaza.Congelada ? ResultadoReglaPlaza.Ok : ResultadoReglaPlaza.NoCongelada;
            default:
                return ResultadoReglaPlaza.Ok;
        }
    }
}
