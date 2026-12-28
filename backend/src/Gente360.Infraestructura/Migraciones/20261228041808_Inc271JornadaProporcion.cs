using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc271JornadaProporcion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "proporcion",
                table: "jornada",
                type: "numeric(4,3)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(4,3)",
                oldDefaultValue: 1m);

            // Todas las filas traian 1 por el valor por defecto (nunca hubo pantalla para indicarlo): no es un dato confirmado.
            migrationBuilder.Sql("UPDATE jornada SET proporcion = NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE jornada SET proporcion = 1 WHERE proporcion IS NULL;");
            migrationBuilder.AlterColumn<decimal>(
                name: "proporcion",
                table: "jornada",
                type: "numeric(4,3)",
                nullable: false,
                defaultValue: 1m,
                oldClrType: typeof(decimal),
                oldType: "numeric(4,3)",
                oldNullable: true);
        }
    }
}
