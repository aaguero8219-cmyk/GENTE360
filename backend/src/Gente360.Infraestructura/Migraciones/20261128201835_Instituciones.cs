using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Instituciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "institucion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    paquete_normativo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    terminologia = table.Column<string>(type: "jsonb", nullable: false),
                    marca = table.Column<string>(type: "jsonb", nullable: false),
                    modulos = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_institucion", x => x.id);
                });

            // Tabla GLOBAL (catalogo de tenants): SIN RLS. La app solo necesita leer/crear/editar.
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON institucion TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "institucion");
        }
    }
}
