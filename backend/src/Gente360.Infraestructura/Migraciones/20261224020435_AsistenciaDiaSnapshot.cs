using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AsistenciaDiaSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dia_asistencia",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    estado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    hora_entrada_efectiva = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    hora_salida_efectiva = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    minutos_tarde = table.Column<int>(type: "integer", nullable: true),
                    minutos_salida_temprana = table.Column<int>(type: "integer", nullable: true),
                    justificado = table.Column<bool>(type: "boolean", nullable: false),
                    cobertura = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    procesado = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dia_asistencia", x => x.id);
                    table.ForeignKey(
                        name: "FK_dia_asistencia_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_dia_asistencia_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_dia_asistencia_persona_id_institucion_id",
                table: "dia_asistencia",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_dia_asistencia_inst_persona_fecha",
                table: "dia_asistencia",
                columns: new[] { "institucion_id", "persona_id", "fecha" },
                unique: true);

            // --- RLS por institucion y DML completo para el rol de la app (upsert necesita UPDATE). ---
            migrationBuilder.Sql("ALTER TABLE dia_asistencia ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON dia_asistencia USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON dia_asistencia TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dia_asistencia");
        }
    }
}
