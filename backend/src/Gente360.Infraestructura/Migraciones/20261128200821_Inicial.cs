using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "institucion_demo_rls",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_institucion_demo_rls", x => x.id);
                });

            // --- Rol de la aplicacion: LOGIN, no propietario, sin SUPERUSER ni BYPASSRLS. ---
            // Sin contrasena en el repo: se asigna fuera de banda (ALTER ROLE ... PASSWORD).
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'gente360_app') THEN
        CREATE ROLE gente360_app LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOINHERIT;
    END IF;
END
$$;");
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA public TO gente360_app;");

            // --- SOPORTE DE PRUEBAS: RLS sobre la tabla demo. Las tablas reales con RLS llegan en tareas posteriores. ---
            migrationBuilder.Sql("ALTER TABLE institucion_demo_rls ENABLE ROW LEVEL SECURITY;");
            // NULLIF: tras RESET, una variable personalizada devuelve '' (no NULL); '' no se puede castear a bigint.
            // Sin variable -> NULL -> la fila no pasa. Sin WITH CHECK explicito, USING tambien se aplica a INSERT/UPDATE.
            migrationBuilder.Sql(@"
CREATE POLICY aislamiento_institucion ON institucion_demo_rls
    USING (institucion_id = NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON institucion_demo_rls TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // El rol gente360_app es del cluster (no de la base): Down no lo elimina; la policy y los grants caen con la tabla.
            migrationBuilder.DropTable(
                name: "institucion_demo_rls");
        }
    }
}
