using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AsistenciaMarca : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "marca",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    momento = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    origen = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    creado_por = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_marca", x => x.id);
                    table.ForeignKey(
                        name: "FK_marca_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_marca_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_marca_institucion_id_persona_id_fecha",
                table: "marca",
                columns: new[] { "institucion_id", "persona_id", "fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_marca_persona_id_institucion_id",
                table: "marca",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion y bitacora append-only: el rol de la app solo puede leer e insertar. ---
            migrationBuilder.Sql("ALTER TABLE marca ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY aislamiento_institucion ON marca
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT ON marca TO gente360_app;");

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('asistencia','marcar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'asistencia' AND accion = 'marcar');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'asistencia' AND accion = 'marcar';");

            migrationBuilder.DropTable(
                name: "marca");
        }
    }
}
