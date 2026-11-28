using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class PeriodosNoComputables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "periodo_no_computable",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    desde = table.Column<DateOnly>(type: "date", nullable: false),
                    hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_periodo_no_computable", x => x.id);
                    table.CheckConstraint("ck_periodo_no_computable_fechas", "hasta IS NULL OR hasta >= desde");
                    table.CheckConstraint("ck_periodo_no_computable_tipo", "tipo IN ('licencia_sin_goce')");
                    table.ForeignKey(
                        name: "FK_periodo_no_computable_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_periodo_no_computable_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_periodo_no_computable_institucion_id_persona_id",
                table: "periodo_no_computable",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_periodo_no_computable_persona_id_institucion_id",
                table: "periodo_no_computable",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            migrationBuilder.Sql("ALTER TABLE periodo_no_computable ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY aislamiento_institucion ON periodo_no_computable
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON periodo_no_computable TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "periodo_no_computable");
        }
    }
}
