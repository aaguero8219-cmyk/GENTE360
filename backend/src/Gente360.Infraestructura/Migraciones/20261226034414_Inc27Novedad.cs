using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27Novedad : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "novedad_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    reconocimiento_id = table.Column<long>(type: "bigint", nullable: true),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    puntos = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    proporcion = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    fecha_efectiva = table.Column<DateOnly>(type: "date", nullable: false),
                    estado_entrega = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_entrega = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_novedad_carrera", x => x.id);
                    table.UniqueConstraint("AK_novedad_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_novedad_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_novedad_carrera_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_novedad_carrera_reconocimiento_carrera_reconocimiento_id_in~",
                        columns: x => new { x.reconocimiento_id, x.institucion_id },
                        principalTable: "reconocimiento_carrera",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_novedad_carrera_institucion_id_estado_entrega",
                table: "novedad_carrera",
                columns: new[] { "institucion_id", "estado_entrega" });

            migrationBuilder.CreateIndex(
                name: "IX_novedad_carrera_institucion_id_persona_id",
                table: "novedad_carrera",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_novedad_carrera_persona_id_institucion_id",
                table: "novedad_carrera",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_novedad_carrera_reconocimiento_id_institucion_id",
                table: "novedad_carrera",
                columns: new[] { "reconocimiento_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_novedad_carrera_reconocimiento_tipo",
                table: "novedad_carrera",
                columns: new[] { "reconocimiento_id", "tipo" },
                unique: true,
                filter: "reconocimiento_id IS NOT NULL AND tipo = 'Baja'");

            // --- RLS por institucion y DML para el rol de la app. Agregado con estado: sin DELETE. ---
            migrationBuilder.Sql("ALTER TABLE novedad_carrera ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON novedad_carrera USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON novedad_carrera TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "novedad_carrera");
        }
    }
}
