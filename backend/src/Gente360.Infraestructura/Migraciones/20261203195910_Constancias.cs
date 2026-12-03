using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Constancias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "constancia_emitida",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    numero = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    codigo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    huella_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    referencia_objeto = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    contenido_snapshot_json = table.Column<string>(type: "jsonb", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    emitido_por = table.Column<long>(type: "bigint", nullable: false),
                    fecha_emision = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    anulado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_anulacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_anulacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_constancia_emitida", x => x.id);
                    table.UniqueConstraint("AK_constancia_emitida_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_constancia_emitida_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_constancia_emitida_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "verificacion_constancia",
                columns: table => new
                {
                    codigo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    institucion_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    persona_nombre = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_emision = table.Column<DateOnly>(type: "date", nullable: false),
                    huella_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    vigente = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_verificacion_constancia", x => x.codigo);
                    table.ForeignKey(
                        name: "FK_verificacion_constancia_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_constancia_emitida_institucion_id_persona_id",
                table: "constancia_emitida",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_constancia_emitida_persona_id_institucion_id",
                table: "constancia_emitida",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_constancia_institucion_numero",
                table: "constancia_emitida",
                columns: new[] { "institucion_id", "numero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_verificacion_constancia_institucion_id",
                table: "verificacion_constancia",
                column: "institucion_id");

            // --- constancia_emitida: tabla del tenant con RLS por institucion (patron del kernel).
            //     UPDATE se concede para poder anular (marcar Estado=Anulada). ---
            migrationBuilder.Sql("ALTER TABLE constancia_emitida ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON constancia_emitida USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON constancia_emitida TO gente360_app;");

            // --- verificacion_constancia: SIN RLS a proposito (diseno 5.1.3): el endpoint publico
            //     la lee por codigo entre instituciones. UPDATE para voltear 'vigente' al anular. ---
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON verificacion_constancia TO gente360_app;");

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('constancias','emitir') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'constancias' AND accion = 'emitir');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'constancias' AND accion = 'emitir';");
            migrationBuilder.DropTable(
                name: "constancia_emitida");

            migrationBuilder.DropTable(
                name: "verificacion_constancia");
        }
    }
}
