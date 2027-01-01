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
    public void Todos_cubre_los_cuarenta_y_nueve_tipos_sin_duplicados_y_con_destino()
    {
        Assert.Equal(50, CatalogoTiposNotificacion.Todos.Count);
        Assert.Equal(CatalogoTiposNotificacion.Todos.Count, CatalogoTiposNotificacion.Todos.Select(t => t.Tipo).Distinct().Count());
        Assert.All(CatalogoTiposNotificacion.Todos, t =>
        {
            Assert.True(t.Tipo.Length <= 60);
            Assert.NotEmpty(t.Destinos);
        });
    }

    [Fact]
    public void Constancia_oficial_solicitada_va_a_quien_emite_constancias_por_correo()
    {
        var e = CatalogoTiposNotificacion.Para("constancia_oficial_solicitada");
        Assert.NotNull(e);
        Assert.Contains(e!.Destinos, d => d is ReglaDestino.RolConPermiso { Recurso: "constancias", Accion: "emitir" });
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Constancia_oficial_firmada_va_a_la_persona_por_correo()
    {
        var e = CatalogoTiposNotificacion.Para("constancia_oficial_firmada");
        Assert.NotNull(e);
        Assert.Contains(e!.Destinos, d => d is ReglaDestino.PersonaDeLaEntidad);
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Accion_personal_para_firma_va_a_todos_los_aprobadores_de_la_cadena()
    {
        var e = CatalogoTiposNotificacion.Para("accion_personal_para_firma");
        Assert.NotNull(e);
        Assert.Contains(e!.Destinos, d => d is ReglaDestino.AprobadoresDeLaCadena);
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Firma_no_completada_va_al_solicitante_y_a_rh_por_correo()
    {
        var e = CatalogoTiposNotificacion.Para("firma_no_completada");
        Assert.NotNull(e);
        Assert.Contains(e!.Destinos, d => d is ReglaDestino.Solicitante);
        Assert.Contains(e.Destinos, d => d is ReglaDestino.RolConPermiso { Recurso: "constancias", Accion: "emitir" });
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Carrera_resolucion_pendiente_aplicar_va_a_quien_resuelve_por_correo()
    {
        var e = CatalogoTiposNotificacion.Para("carrera_resolucion_pendiente_aplicar");
        Assert.NotNull(e);
        Assert.Equal(SeveridadNotificacion.Aviso, e!.Severidad);
        Assert.Equal(new ReglaDestino.RolConPermiso("carrera", "resolver"), Assert.Single(e.Destinos));
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Accion_personal_pendiente_aplicar_va_a_rh_por_correo()
    {
        var e = CatalogoTiposNotificacion.Para("accion_personal_pendiente_aplicar");
        Assert.NotNull(e);
        Assert.Equal(SeveridadNotificacion.Aviso, e!.Severidad);
        Assert.Contains(e.Destinos, d => d is ReglaDestino.RolConPermiso { Recurso: "personas", Accion: "ver.todas" });
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Theory]
    [InlineData("planilla_normativa_publicada", SeveridadNotificacion.Info)]
    [InlineData("planilla_normativa_faltante", SeveridadNotificacion.Aviso)]
    public void Normativa_de_planilla_va_a_quien_configura_planilla_por_correo(string tipo, SeveridadNotificacion severidad)
    {
        var e = CatalogoTiposNotificacion.Para(tipo);
        Assert.NotNull(e);
        Assert.Equal(severidad, e!.Severidad);
        var destino = Assert.Single(e.Destinos);
        Assert.Equal(new ReglaDestino.RolConPermiso("planilla", "configurar"), destino);
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Escala_por_aprobar_va_a_quien_revisa_planilla()
    {
        var e = CatalogoTiposNotificacion.Para("planilla_escala_por_aprobar");
        Assert.NotNull(e);
        Assert.Equal(SeveridadNotificacion.Aviso, e!.Severidad);
        Assert.Equal(new ReglaDestino.RolConPermiso("planilla", "revisar"), Assert.Single(e.Destinos));
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Acciones_pendientes_van_a_quien_calcula_planilla()
    {
        var e = CatalogoTiposNotificacion.Para("acciones_pendientes_enviar_firmar");
        Assert.NotNull(e);
        Assert.Equal(SeveridadNotificacion.Aviso, e!.Severidad);
        Assert.Equal(new ReglaDestino.RolConPermiso("planilla", "calcular"), Assert.Single(e.Destinos));
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Salario_revertido_va_a_quien_ve_planilla()
    {
        var e = CatalogoTiposNotificacion.Para("accion_personal_salario_revertido");
        Assert.NotNull(e);
        Assert.Equal(SeveridadNotificacion.Aviso, e!.Severidad);
        Assert.Equal(new ReglaDestino.RolConPermiso("planilla", "ver"), Assert.Single(e.Destinos));
        Assert.Equal(new[] { CanalEntrega.Correo }, e.Canales);
    }

    [Fact]
    public void Valores_de_enum_caben_en_varchar_20()
    {
        foreach (var tipo in new[] { typeof(SeveridadNotificacion), typeof(CanalEntrega), typeof(EstadoEntrega) })
            Assert.All(Enum.GetNames(tipo), n => Assert.True(n.Length <= 20));
    }
}
