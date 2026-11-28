using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class SeguridadIntegridad : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // --- Integridad entre tenants: las FK no respetan RLS, asi que el join debe coincidir en institucion_id. ---
            // Con institucion_id NULL (filas de plataforma) la FK compuesta MATCH SIMPLE no se exige.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_usuario_id_institucion ON usuario (id, institucion_id);");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_rol_id_institucion ON rol (id, institucion_id);");
            migrationBuilder.Sql("ALTER TABLE usuario_rol ADD CONSTRAINT fk_usuario_rol_rol_inst FOREIGN KEY (rol_id, institucion_id) REFERENCES rol (id, institucion_id);");
            migrationBuilder.Sql("ALTER TABLE usuario_rol ADD CONSTRAINT fk_usuario_rol_usuario_inst FOREIGN KEY (usuario_id, institucion_id) REFERENCES usuario (id, institucion_id);");
            migrationBuilder.Sql("ALTER TABLE rol_permiso ADD CONSTRAINT fk_rol_permiso_rol_inst FOREIGN KEY (rol_id, institucion_id) REFERENCES rol (id, institucion_id);");

            // --- permiso es catalogo GLOBAL: la app solo lee; el catalogo se siembra aqui (corre como admin). ---
            migrationBuilder.Sql("REVOKE INSERT ON permiso FROM gente360_app;");
            migrationBuilder.Sql(@"
INSERT INTO permiso (recurso, accion) VALUES
 ('personas','ver'),('personas','editar'),
 ('expediente','ver'),('expediente','editar'),
 ('usuarios','ver'),('usuarios','editar'),
 ('roles','ver'),('roles','editar'),
 ('bitacora','ver')
ON CONFLICT (recurso, accion) DO NOTHING;");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE rol_permiso DROP CONSTRAINT IF EXISTS fk_rol_permiso_rol_inst;");
            migrationBuilder.Sql("ALTER TABLE usuario_rol DROP CONSTRAINT IF EXISTS fk_usuario_rol_usuario_inst;");
            migrationBuilder.Sql("ALTER TABLE usuario_rol DROP CONSTRAINT IF EXISTS fk_usuario_rol_rol_inst;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_rol_id_institucion;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_usuario_id_institucion;");
            migrationBuilder.Sql("GRANT INSERT ON permiso TO gente360_app;");

        }
    }
}
