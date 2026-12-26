using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27EvaluacionSalario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evaluacion_anual",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    calificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fuente = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    justificacion_excepcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    documento_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluacion_anual", x => x.id);
                    table.UniqueConstraint("AK_evaluacion_anual_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_evaluacion_anual_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_evaluacion_anual_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "salario_referencia",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    salario_compuesto_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    fecha_corte = table.Column<DateOnly>(type: "date", nullable: false),
                    fuente = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_salario_referencia", x => x.id);
                    table.UniqueConstraint("AK_salario_referencia_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_salario_referencia_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_salario_referencia_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_evaluacion_anual_persona_id_institucion_id",
                table: "evaluacion_anual",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_evaluacion_anual_persona_anio",
                table: "evaluacion_anual",
                columns: new[] { "institucion_id", "persona_id", "anio" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_salario_referencia_institucion_id_persona_id_fecha_corte",
                table: "salario_referencia",
                columns: new[] { "institucion_id", "persona_id", "fecha_corte" });

            migrationBuilder.CreateIndex(
                table: "salario_referencia",
                name: "IX_salario_referencia_persona_id_institucion_id",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion. Historico/insumo: solo SELECT, INSERT (sin UPDATE ni DELETE; correcciones = nuevo registro de mayor fecha de corte / evaluacion inmutable). ---
            foreach (var tabla in new[] { "evaluacion_anual", "salario_referencia" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT ON {tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "evaluacion_anual");

            migrationBuilder.DropTable(
                name: "salario_referencia");
        }
    }
}
