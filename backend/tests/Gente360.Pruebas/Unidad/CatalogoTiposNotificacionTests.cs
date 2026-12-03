using Gente360.Dominio.Notificaciones;

namespace Gente360.Pruebas.Unidad;

public sealed class CatalogoTiposNotificacionTests
{
    [Fact]
    public void Vencimiento_plazo_fijo_va_a_jefatura_y_rh_con_correo_y_push()
    {
        var e = CatalogoTiposNotificacion.Para("venc_nombramiento_plazo_fijo");
        Assert.NotNull(e);
        Assert.Equal(SeveridadNotificacion.Aviso, e!.Severidad);
        Assert.Contains(e.Destinos, d => d is ReglaDestino.JefaturaUnidad);
        Assert.Contains(e.Destinos, d => d is ReglaDestino.RolConPermiso { Recurso: "personas", Accion: "ver.todas" });
        Assert.Contains(CanalEntrega.Correo, e.Canales);
        Assert.Contains(CanalEntrega.Push, e.Canales);
    }

    [Fact]
    public void Vacaciones_resuelta_va_al_solicitante_solo_con_correo_extra()
    {
        var e = CatalogoTiposNotificacion.Para("solicitud_vacaciones_resuelta");
        Assert.NotNull(e);
        Assert.Contains(e!.Destinos, d => d is ReglaDestino.Solicitante);
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Accion_personal_va_a_solicitante_y_persona_afectada()
    {
        var e = CatalogoTiposNotificacion.Para("accion_personal_resuelta");
        Assert.NotNull(e);
        Assert.Contains(e!.Destinos, d => d is ReglaDestino.Solicitante);
        Assert.Contains(e.Destinos, d => d is ReglaDestino.PersonaDeLaEntidad);
    }

    [Fact]
    public void Tipo_desconocido_devuelve_null() =>
        Assert.Null(CatalogoTiposNotificacion.Para("desconocido"));

    [Fact]
    public void Todos_cubre_los_doce_tipos_sin_duplicados_y_con_destino()
    {
        Assert.Equal(12, CatalogoTiposNotificacion.Todos.Count);
        Assert.Equal(CatalogoTiposNotificacion.Todos.Count, CatalogoTiposNotificacion.Todos.Select(t => t.Tipo).Distinct().Count());
        Assert.All(CatalogoTiposNotificacion.Todos, t =>
        {
            Assert.True(t.Tipo.Length <= 60);
            Assert.NotEmpty(t.Destinos);
        });
    }

    [Fact]
    public void Valores_de_enum_caben_en_varchar_20()
    {
        foreach (var tipo in new[] { typeof(SeveridadNotificacion), typeof(CanalEntrega), typeof(EstadoEntrega) })
            Assert.All(Enum.GetNames(tipo), n => Assert.True(n.Length <= 20));
    }
}
