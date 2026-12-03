using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class ActualizacionDatos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "solicitud_actualizacion_datos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    cambios_json = table.Column<string>(type: "jsonb", nullable: false),
                    valores_anteriores_json = table.Column<string>(type: "jsonb", nullable: false),
                    justificacion = table.Column<string>(type: "text", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    solicitado_por = table.Column<long>(type: "bigint", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_resolucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_resolucion = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_actualizacion_datos", x => x.id);
                    table.UniqueConstraint("AK_solicitud_actualizacion_datos_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_solicitud_actualizacion_datos_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_actualizacion_datos_persona_persona_id_institucio~",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_actualizacion_datos_institucion_id_persona_id",
                table: "solicitud_actualizacion_datos",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_actualizacion_datos_persona_id_institucion_id",
                table: "solicitud_actualizacion_datos",
                columns: new[] { "persona_id", "institucion_id" });

            // --- solicitud_actualizacion_datos: tabla del tenant con RLS por institucion (patron del kernel).
            //     UPDATE se concede para poder resolver (aprobar/rechazar/cancelar). ---
            migrationBuilder.Sql("ALTER TABLE solicitud_actualizacion_datos ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON solicitud_actualizacion_datos USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON solicitud_actualizacion_datos TO gente360_app;");

            // --- Una sola solicitud pendiente (estado 'Solicitada') por persona: indice parcial unico.
            //     El enum persiste como el texto 'Solicitada', por lo que el literal es correcto. ---
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_actualizacion_pendiente ON solicitud_actualizacion_datos (institucion_id, persona_id) WHERE estado = 'Solicitada';");

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('actualizacion','aprobar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'actualizacion' AND accion = 'aprobar');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'actualizacion' AND accion = 'aprobar';");
            // El indice parcial ux_actualizacion_pendiente se elimina junto con la tabla.
            migrationBuilder.DropTable(
                name: "solicitud_actualizacion_datos");
        }
    }
}
