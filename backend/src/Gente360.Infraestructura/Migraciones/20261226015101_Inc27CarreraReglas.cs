using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27CarreraReglas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "regla_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    regimen = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    tipo_atestado = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    puntos_por_unidad = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: true),
                    horas_por_punto = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: true),
                    max_puntos_por_actividad = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: true),
                    tope_total_capacitacion = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: true),
                    anios_vigencia = table.Column<int>(type: "integer", nullable: false),
                    norma = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_regla_carrera", x => x.id);
                    table.UniqueConstraint("AK_regla_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_regla_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "valor_punto_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    monto = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    resolucion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_valor_punto_carrera", x => x.id);
                    table.UniqueConstraint("AK_valor_punto_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_valor_punto_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_regla_carrera_institucion_id",
                table: "regla_carrera",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_valor_punto_carrera_institucion_id",
                table: "valor_punto_carrera",
                column: "institucion_id");

            // --- Sin traslape de vigencias por (institucion, regimen, tipo de atestado); VigenteHasta nulo = abierta. ---
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(@"
ALTER TABLE regla_carrera ADD CONSTRAINT ex_regla_carrera_vigencia
    EXCLUDE USING gist (
        institucion_id WITH =,
        regimen WITH =,
        tipo_atestado WITH =,
        daterange(vigente_desde, vigente_hasta, '[]') WITH &&);");

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "regla_carrera", "valor_punto_carrera" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "regla_carrera");

            migrationBuilder.DropTable(
                name: "valor_punto_carrera");
        }
    }
}
