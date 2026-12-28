using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AsistenciaMarcaUbicacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "dentro_del_sitio",
                table: "marca",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "exactitud_metros",
                table: "marca",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "latitud",
                table: "marca",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "longitud",
                table: "marca",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "sitio_trabajo_id",
                table: "marca",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_marca_sitio_trabajo_id_institucion_id",
                table: "marca",
                columns: new[] { "sitio_trabajo_id", "institucion_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_marca_sitio_trabajo_sitio_trabajo_id_institucion_id",
                table: "marca",
                columns: new[] { "sitio_trabajo_id", "institucion_id" },
                principalTable: "sitio_trabajo",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_marca_sitio_trabajo_sitio_trabajo_id_institucion_id",
                table: "marca");

            migrationBuilder.DropIndex(
                name: "IX_marca_sitio_trabajo_id_institucion_id",
                table: "marca");

            migrationBuilder.DropColumn(
                name: "dentro_del_sitio",
                table: "marca");

            migrationBuilder.DropColumn(
                name: "exactitud_metros",
                table: "marca");

            migrationBuilder.DropColumn(
                name: "latitud",
                table: "marca");

            migrationBuilder.DropColumn(
                name: "longitud",
                table: "marca");

            migrationBuilder.DropColumn(
                name: "sitio_trabajo_id",
                table: "marca");
        }
    }
}
