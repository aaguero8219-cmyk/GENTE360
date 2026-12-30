namespace Gente360.Dominio.Planillas.Novedades;

/// <summary>De donde llega una novedad de planilla: sincronizada de Gente 360 (nombramiento, cese, carrera) o registrada a mano.</summary>
public enum OrigenNovedad
{
    Nombramiento,
    Cese,
    Carrera,
    Manual,
}
