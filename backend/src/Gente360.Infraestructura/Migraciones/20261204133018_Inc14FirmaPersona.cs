using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc14FirmaPersona : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "persona_id",
                table: "solicitud_firma",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_firma_institucion_id_persona_id",
                table: "solicitud_firma",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_firma_persona_id_institucion_id",
                table: "solicitud_firma",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_solicitud_firma_persona_persona_id_institucion_id",
                table: "solicitud_firma",
                columns: new[] { "persona_id", "institucion_id" },
                principalTable: "persona",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_solicitud_firma_persona_persona_id_institucion_id",
                table: "solicitud_firma");

            migrationBuilder.DropIndex(
                name: "IX_solicitud_firma_institucion_id_persona_id",
                table: "solicitud_firma");

            migrationBuilder.DropIndex(
                name: "IX_solicitud_firma_persona_id_institucion_id",
                table: "solicitud_firma");

            migrationBuilder.DropColumn(
                name: "persona_id",
                table: "solicitud_firma");
        }
    }
}
