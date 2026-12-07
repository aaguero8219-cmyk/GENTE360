using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AsistenciaJornada : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "jornada",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    tolerancia_entrada_minutos = table.Column<int>(type: "integer", nullable: false),
                    tolerancia_salida_minutos = table.Column<int>(type: "integer", nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jornada", x => x.id);
                    table.UniqueConstraint("AK_jornada_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_jornada_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "asignacion_jornada",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    jornada_id = table.Column<long>(type: "bigint", nullable: false),
                    vigencia_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigencia_hasta = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_asignacion_jornada", x => x.id);
                    table.ForeignKey(
                        name: "FK_asignacion_jornada_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_asignacion_jornada_jornada_jornada_id_institucion_id",
                        columns: x => new { x.jornada_id, x.institucion_id },
                        principalTable: "jornada",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_asignacion_jornada_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "jornada_dia",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    jornada_id = table.Column<long>(type: "bigint", nullable: false),
                    dia_semana = table.Column<short>(type: "smallint", nullable: false),
                    es_laborable = table.Column<bool>(type: "boolean", nullable: false),
                    hora_entrada = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    hora_salida = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    inicio_almuerzo = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    fin_almuerzo = table.Column<TimeOnly>(type: "time without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jornada_dia", x => x.id);
                    table.ForeignKey(
                        name: "FK_jornada_dia_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_jornada_dia_jornada_jornada_id_institucion_id",
                        columns: x => new { x.jornada_id, x.institucion_id },
                        principalTable: "jornada",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_asignacion_jornada_institucion_id_persona_id_vigencia_desde",
                table: "asignacion_jornada",
                columns: new[] { "institucion_id", "persona_id", "vigencia_desde" });

            migrationBuilder.CreateIndex(
                name: "IX_asignacion_jornada_jornada_id_institucion_id",
                table: "asignacion_jornada",
                columns: new[] { "jornada_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_asignacion_jornada_persona_id_institucion_id",
                table: "asignacion_jornada",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_jornada_institucion_codigo",
                table: "jornada",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_jornada_dia_institucion_id",
                table: "jornada_dia",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_jornada_dia_jornada_id_institucion_id",
                table: "jornada_dia",
                columns: new[] { "jornada_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_jornada_dia_jornada_dia",
                table: "jornada_dia",
                columns: new[] { "jornada_id", "dia_semana" },
                unique: true);

            // --- Una sola jornada vigente por persona y dia: sin solape de rangos semiabiertos [desde, hasta). ---
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(@"
ALTER TABLE asignacion_jornada ADD CONSTRAINT ex_asignacion_jornada_persona
    EXCLUDE USING gist (
        institucion_id WITH =,
        persona_id WITH =,
        daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&);");

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "jornada", "jornada_dia", "asignacion_jornada" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"
CREATE POLICY aislamiento_institucion ON {tabla}
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('asistencia','configurar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'asistencia' AND accion = 'configurar');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'asistencia' AND accion = 'configurar';");

            migrationBuilder.DropTable(
                name: "asignacion_jornada");

            migrationBuilder.DropTable(
                name: "jornada_dia");

            migrationBuilder.DropTable(
                name: "jornada");
        }
    }
}
