using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class UsuarioPersonaAlcance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "persona_id",
                table: "usuario",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_usuario_persona_id_institucion_id",
                table: "usuario",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_usuario_persona_persona_id_institucion_id",
                table: "usuario",
                columns: new[] { "persona_id", "institucion_id" },
                principalTable: "persona",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            // Permiso de alcance total (RF-SEG-02): catalogo global, se siembra aqui (la app no puede insertar en permiso).
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('personas','ver.todas') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'personas' AND accion = 'ver.todas');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'personas' AND accion = 'ver.todas';");
            migrationBuilder.DropForeignKey(
                name: "FK_usuario_persona_persona_id_institucion_id",
                table: "usuario");

            migrationBuilder.DropIndex(
                name: "IX_usuario_persona_id_institucion_id",
                table: "usuario");

            migrationBuilder.DropColumn(
                name: "persona_id",
                table: "usuario");
        }
    }
}
