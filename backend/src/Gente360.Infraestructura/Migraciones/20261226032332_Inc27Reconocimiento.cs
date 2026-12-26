using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27Reconocimiento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reconocimiento_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: true),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    atestado_tipo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    atestado_id = table.Column<long>(type: "bigint", nullable: true),
                    origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    referencia_atestado_externo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    puntos = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    rige = table.Column<DateOnly>(type: "date", nullable: false),
                    ultimo_dia_pago = table.Column<DateOnly>(type: "date", nullable: true),
                    sin_vencimiento = table.Column<bool>(type: "boolean", nullable: false),
                    regla_aplicada_id = table.Column<long>(type: "bigint", nullable: false),
                    valor_punto_snapshot = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    causa_cierre = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    norma_sustento = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    documento_sustento_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reconocimiento_carrera", x => x.id);
                    table.UniqueConstraint("AK_reconocimiento_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.CheckConstraint("ck_reconocimiento_sin_vencimiento_sustento", "NOT sin_vencimiento OR (norma_sustento IS NOT NULL AND documento_sustento_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_reconocimiento_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_reconocimiento_carrera_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reconocimiento_carrera_regla_carrera_regla_aplicada_id_inst~",
                        columns: x => new { x.regla_aplicada_id, x.institucion_id },
                        principalTable: "regla_carrera",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "saldo_horas_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    modalidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    horas_recibidas = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    horas_usadas = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    horas_disponibles = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    horas_perdidas = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    curso_origen_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_saldo_horas_carrera", x => x.id);
                    table.UniqueConstraint("AK_saldo_horas_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_saldo_horas_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_saldo_horas_carrera_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reconocimiento_carrera_institucion_id_persona_id",
                table: "reconocimiento_carrera",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_reconocimiento_carrera_persona_id_institucion_id",
                table: "reconocimiento_carrera",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_reconocimiento_carrera_regla_aplicada_id_institucion_id",
                table: "reconocimiento_carrera",
                columns: new[] { "regla_aplicada_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_reconocimiento_carrera_atestado_local",
                table: "reconocimiento_carrera",
                columns: new[] { "institucion_id", "atestado_tipo", "atestado_id" },
                unique: true,
                filter: "origen = 'Local'");

            migrationBuilder.CreateIndex(
                name: "ux_reconocimiento_carrera_referencia_externa",
                table: "reconocimiento_carrera",
                columns: new[] { "persona_id", "referencia_atestado_externo" },
                unique: true,
                filter: "origen <> 'Local' AND referencia_atestado_externo IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_saldo_horas_carrera_institucion_id_persona_id",
                table: "saldo_horas_carrera",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_saldo_horas_carrera_persona_id_institucion_id",
                table: "saldo_horas_carrera",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion y DML para el rol de la app. Agregados con estado: sin DELETE. ---
            foreach (var tabla in new[] { "reconocimiento_carrera", "saldo_horas_carrera" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE ON {tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reconocimiento_carrera");

            migrationBuilder.DropTable(
                name: "saldo_horas_carrera");
        }
    }
}
