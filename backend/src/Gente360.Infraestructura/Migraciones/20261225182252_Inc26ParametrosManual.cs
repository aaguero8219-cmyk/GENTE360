using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc26ParametrosManual : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "parametros_manual_puestos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_aprobadora_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parametros_manual_puestos", x => x.id);
                    table.ForeignKey(
                        name: "FK_parametros_manual_puestos_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_parametros_manual_puestos_persona_persona_aprobadora_id_ins~",
                        columns: x => new { x.persona_aprobadora_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_parametros_manual_puestos_persona_aprobadora_id_institucion~",
                table: "parametros_manual_puestos",
                columns: new[] { "persona_aprobadora_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_parametros_manual_puestos_institucion",
                table: "parametros_manual_puestos",
                column: "institucion_id",
                unique: true);

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            migrationBuilder.Sql("ALTER TABLE parametros_manual_puestos ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON parametros_manual_puestos USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON parametros_manual_puestos TO gente360_app;");

            // --- Permisos del recurso manual-puestos (sin grants a roles: es configuracion de negocio de cada institucion). ---
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('manual-puestos','ver'),('manual-puestos','gestionar'),('manual-puestos','aprobar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'manual-puestos');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'manual-puestos';");
            migrationBuilder.DropTable(
                name: "parametros_manual_puestos");
        }
    }
}
