using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Vacaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "programa_vacaciones_id",
                table: "persona",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "aprobador_vacaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    unidad_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_aprobador_vacaciones", x => x.id);
                    table.ForeignKey(
                        name: "FK_aprobador_vacaciones_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_aprobador_vacaciones_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_aprobador_vacaciones_unidad_unidad_id_institucion_id",
                        columns: x => new { x.unidad_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "feriado",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feriado", x => x.id);
                    table.ForeignKey(
                        name: "FK_feriado_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "programa_vacaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_programa_vacaciones", x => x.id);
                    table.UniqueConstraint("AK_programa_vacaciones_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_programa_vacaciones_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "solicitud_vacaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    fecha_hasta = table.Column<DateOnly>(type: "date", nullable: false),
                    dias_habiles = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<int>(type: "integer", nullable: false),
                    observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    solicitado_por = table.Column<long>(type: "bigint", nullable: false),
                    aprobado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_resolucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_vacaciones", x => x.id);
                    table.ForeignKey(
                        name: "FK_solicitud_vacaciones_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_vacaciones_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tramo_vacaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    programa_id = table.Column<long>(type: "bigint", nullable: false),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    desde_meses = table.Column<int>(type: "integer", nullable: false),
                    dias_habiles_por_anio = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tramo_vacaciones", x => x.id);
                    table.ForeignKey(
                        name: "FK_tramo_vacaciones_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_tramo_vacaciones_programa_vacaciones_programa_id_institucio~",
                        columns: x => new { x.programa_id, x.institucion_id },
                        principalTable: "programa_vacaciones",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_persona_programa_vacaciones_id_institucion_id",
                table: "persona",
                columns: new[] { "programa_vacaciones_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_aprobador_vacaciones_institucion_id",
                table: "aprobador_vacaciones",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_aprobador_vacaciones_persona_id_institucion_id",
                table: "aprobador_vacaciones",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_aprobador_vacaciones_unidad_id_institucion_id",
                table: "aprobador_vacaciones",
                columns: new[] { "unidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_aprobador_vacaciones_unidad_id_persona_id",
                table: "aprobador_vacaciones",
                columns: new[] { "unidad_id", "persona_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_feriado_institucion_id_fecha",
                table: "feriado",
                columns: new[] { "institucion_id", "fecha" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_programa_vacaciones_institucion_id",
                table: "programa_vacaciones",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_vacaciones_institucion_id_persona_id",
                table: "solicitud_vacaciones",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_vacaciones_persona_id_institucion_id",
                table: "solicitud_vacaciones",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tramo_vacaciones_institucion_id",
                table: "tramo_vacaciones",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_tramo_vacaciones_programa_id_desde_meses",
                table: "tramo_vacaciones",
                columns: new[] { "programa_id", "desde_meses" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tramo_vacaciones_programa_id_institucion_id",
                table: "tramo_vacaciones",
                columns: new[] { "programa_id", "institucion_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_persona_programa_vacaciones_programa_vacaciones_id_instituc~",
                table: "persona",
                columns: new[] { "programa_vacaciones_id", "institucion_id" },
                principalTable: "programa_vacaciones",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "programa_vacaciones", "tramo_vacaciones", "feriado", "aprobador_vacaciones", "solicitud_vacaciones" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('vacaciones','aprobar'),('vacaciones','configurar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'vacaciones' AND accion IN ('aprobar','configurar'));");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'vacaciones' AND accion IN ('aprobar','configurar');");
            migrationBuilder.DropForeignKey(
                name: "FK_persona_programa_vacaciones_programa_vacaciones_id_instituc~",
                table: "persona");

            migrationBuilder.DropTable(
                name: "aprobador_vacaciones");

            migrationBuilder.DropTable(
                name: "feriado");

            migrationBuilder.DropTable(
                name: "solicitud_vacaciones");

            migrationBuilder.DropTable(
                name: "tramo_vacaciones");

            migrationBuilder.DropTable(
                name: "programa_vacaciones");

            migrationBuilder.DropIndex(
                name: "IX_persona_programa_vacaciones_id_institucion_id",
                table: "persona");

            migrationBuilder.DropColumn(
                name: "programa_vacaciones_id",
                table: "persona");
        }
    }
}
