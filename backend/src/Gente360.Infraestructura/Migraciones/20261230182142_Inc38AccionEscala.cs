using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc38AccionEscala : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "escala_numero",
                table: "solicitud_accion_personal",
                type: "integer",
                nullable: true);

            // Inc 38: numero de la escala que genero la accion; nulo en las acciones creadas a mano.
            migrationBuilder.Sql(@"ALTER TABLE solicitud_accion_personal
  ADD CONSTRAINT ck_solicitud_accion_personal_escala_numero CHECK (escala_numero IS NULL OR escala_numero > 0);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "escala_numero",
                table: "solicitud_accion_personal");
        }
    }
}
