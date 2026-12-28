using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc29ColumnaPlusRetirada : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_columna_estructura_plus_orden",
                schema: "planilla",
                table: "columna_estructura_plus");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "retirada_en",
                schema: "planilla",
                table: "columna_estructura_plus",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_columna_estructura_plus_orden",
                schema: "planilla",
                table: "columna_estructura_plus",
                columns: new[] { "institucion_id", "plus_id", "orden" },
                unique: true,
                filter: "retirada_en IS NULL");

            // Regla de planilla (Inc 28): la app no borra. Las columnas reemplazadas quedan retiradas.
            migrationBuilder.Sql("REVOKE DELETE ON planilla.columna_estructura_plus FROM gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Antes no existian columnas retiradas: se eliminan para poder restaurar el indice unico sobre todas las filas.
            migrationBuilder.Sql("DELETE FROM planilla.columna_estructura_plus WHERE retirada_en IS NOT NULL;");
            migrationBuilder.Sql("GRANT DELETE ON planilla.columna_estructura_plus TO gente360_app;");

            migrationBuilder.DropIndex(
                name: "ux_columna_estructura_plus_orden",
                schema: "planilla",
                table: "columna_estructura_plus");

            migrationBuilder.DropColumn(
                name: "retirada_en",
                schema: "planilla",
                table: "columna_estructura_plus");

            migrationBuilder.CreateIndex(
                name: "ux_columna_estructura_plus_orden",
                schema: "planilla",
                table: "columna_estructura_plus",
                columns: new[] { "institucion_id", "plus_id", "orden" },
                unique: true);
        }
    }
}
