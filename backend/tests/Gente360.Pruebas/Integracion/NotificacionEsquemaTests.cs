using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Esquema de notificaciones (Inc 12): indices unicos (institucion_id, clave_dedup) en
/// notificacion y (institucion_id, endpoint) en suscripcion_push, y RLS habilitada en las
/// 4 tablas. Se verifica contra la base real (Testcontainers) con INSERT directos porque
/// las restricciones viven en PostgreSQL.
/// </summary>
public class NotificacionEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task SembrarNotificacion(DatosTenant d, long inst, long usuarioId, string clave)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlAsync(
            $@"INSERT INTO notificacion (institucion_id, usuario_id, tipo, severidad, titulo, cuerpo, ruta, clave_dedup, leida, fecha_creacion)
               VALUES ({inst}, {usuarioId}, 'evt', 'Info', 'T', 'C', '/x', {clave}, false, now())");
    }

    [Fact]
    public async Task Dos_notificaciones_con_la_misma_clave_dedup_violan_el_indice_unico()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("notif-ux");
        var u = await d.Usuario(inst, "u@notif-ux.test");
        await SembrarNotificacion(d, inst, u, "evt:1:9");

        await using var db = d.Admin();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $@"INSERT INTO notificacion (institucion_id, usuario_id, tipo, severidad, titulo, cuerpo, ruta, clave_dedup, leida, fecha_creacion)
               VALUES ({inst}, {u}, 'evt', 'Info', 'T', 'C', '/x', 'evt:1:9', false, now())"));
        Assert.Contains("23505", ex.ToString());
        Assert.Contains("ux_notificacion_institucion_clave", ex.ToString());
    }

    [Fact]
    public async Task Dos_suscripciones_con_el_mismo_endpoint_violan_el_indice_unico()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("notif-sub");
        var u = await d.Usuario(inst, "u@notif-sub.test");

        await using var db = d.Admin();
        await db.Database.ExecuteSqlAsync(
            $@"INSERT INTO suscripcion_push (institucion_id, usuario_id, endpoint, clave_p256dh, clave_auth, activa, fecha_creacion)
               VALUES ({inst}, {u}, 'https://push/ep1', 'p', 'a', true, now())");

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $@"INSERT INTO suscripcion_push (institucion_id, usuario_id, endpoint, clave_p256dh, clave_auth, activa, fecha_creacion)
               VALUES ({inst}, {u}, 'https://push/ep1', 'p', 'a', true, now())"));
        Assert.Contains("23505", ex.ToString());
        Assert.Contains("ux_suscripcion_endpoint", ex.ToString());
    }

    [Theory]
    [InlineData("notificacion")]
    [InlineData("entrega_notificacion")]
    [InlineData("suscripcion_push")]
    [InlineData("cursor_notificacion")]
    public async Task La_tabla_tiene_rls_habilitada(string tabla)
    {
        await using var db = new DatosTenant(pg).Admin();
        var rls = await db.Database
            .SqlQuery<bool>($@"SELECT relrowsecurity AS ""Value"" FROM pg_class WHERE relname = {tabla}")
            .SingleAsync();
        Assert.True(rls);
    }
}
