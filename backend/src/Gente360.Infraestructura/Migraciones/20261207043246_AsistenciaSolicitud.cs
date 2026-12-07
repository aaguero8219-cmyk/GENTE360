using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AsistenciaSolicitud : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "solicitud_asistencia",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    hora_entrada_propuesta = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    hora_salida_propuesta = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    solicitado_por = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    resuelto_por = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    fecha_resolucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_resolucion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_asistencia", x => x.id);
                    table.ForeignKey(
                        name: "FK_solicitud_asistencia_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_asistencia_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_asistencia_institucion_id_estado",
                table: "solicitud_asistencia",
                columns: new[] { "institucion_id", "estado" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_asistencia_institucion_id_persona_id_fecha",
                table: "solicitud_asistencia",
                columns: new[] { "institucion_id", "persona_id", "fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_asistencia_persona_id_institucion_id",
                table: "solicitud_asistencia",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion; tabla con ciclo de vida: el rol de la app tiene el CRUD completo. ---
            migrationBuilder.Sql("ALTER TABLE solicitud_asistencia ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY aislamiento_institucion ON solicitud_asistencia
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON solicitud_asistencia TO gente360_app;");

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('asistencia','ver'),('asistencia','resolver') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'asistencia' AND accion IN ('ver','resolver'));");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'asistencia' AND accion IN ('ver','resolver');");

            migrationBuilder.DropTable(
                name: "solicitud_asistencia");
        }
    }
}
