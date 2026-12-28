using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc271CadenaPlazo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "plazo_devolucion_dias",
                table: "parametros_carrera",
                type: "integer",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.CreateTable(
                name: "aprobacion_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    aprobador_persona_id = table.Column<long>(type: "bigint", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_aprobacion_carrera", x => x.id);
                    table.UniqueConstraint("AK_aprobacion_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_aprobacion_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_aprobacion_carrera_persona_aprobador_persona_id_institucion~",
                        columns: x => new { x.aprobador_persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_aprobacion_carrera_solicitud_carrera_solicitud_id_instituci~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_carrera",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_parametros_carrera_plazo_devolucion",
                table: "parametros_carrera",
                sql: "plazo_devolucion_dias BETWEEN 1 AND 90");

            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_carrera_aprobador_persona_id_institucion_id",
                table: "aprobacion_carrera",
                columns: new[] { "aprobador_persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_carrera_institucion_id",
                table: "aprobacion_carrera",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_carrera_solicitud_id_institucion_id",
                table: "aprobacion_carrera",
                columns: new[] { "solicitud_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_aprobacion_carrera",
                table: "aprobacion_carrera",
                columns: new[] { "solicitud_id", "orden", "aprobador_persona_id" },
                unique: true);

            // --- Aislamiento por institucion y DML del rol de la app (sin DELETE: los pasos se reinician, no se borran). ---
            migrationBuilder.Sql("ALTER TABLE aprobacion_carrera ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY aislamiento_institucion ON aprobacion_carrera USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON aprobacion_carrera TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "aprobacion_carrera");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parametros_carrera_plazo_devolucion",
                table: "parametros_carrera");

            migrationBuilder.DropColumn(
                name: "plazo_devolucion_dias",
                table: "parametros_carrera");
        }
    }
}
