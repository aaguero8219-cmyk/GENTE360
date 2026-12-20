using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc23DocumentoEntidad : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "entidad_id",
                table: "documento",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "entidad_tipo",
                table: "documento",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_documento_institucion_id_entidad_tipo_entidad_id",
                table: "documento",
                columns: new[] { "institucion_id", "entidad_tipo", "entidad_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_documento_institucion_id_entidad_tipo_entidad_id",
                table: "documento");

            migrationBuilder.DropColumn(
                name: "entidad_id",
                table: "documento");

            migrationBuilder.DropColumn(
                name: "entidad_tipo",
                table: "documento");
        }
    }
}
