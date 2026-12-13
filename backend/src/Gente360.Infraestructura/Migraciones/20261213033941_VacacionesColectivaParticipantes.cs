using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class VacacionesColectivaParticipantes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "participante_proceso_colectivo",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    proceso_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    motivo_exclusion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_participante_proceso_colectivo", x => x.id);
                    table.ForeignKey(
                        name: "FK_participante_proceso_colectivo_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_participante_proceso_colectivo_persona_persona_id_instituci~",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_participante_proceso_colectivo_proceso_colectivo_vacaciones~",
                        columns: x => new { x.proceso_id, x.institucion_id },
                        principalTable: "proceso_colectivo_vacaciones",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_participante_proceso_colectivo_institucion_id",
                table: "participante_proceso_colectivo",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_participante_proceso_colectivo_persona_id_institucion_id",
                table: "participante_proceso_colectivo",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_participante_proceso_colectivo_proceso_id_institucion_id",
                table: "participante_proceso_colectivo",
                columns: new[] { "proceso_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_participante_proceso_colectivo_proceso_id_persona_id",
                table: "participante_proceso_colectivo",
                columns: new[] { "proceso_id", "persona_id" },
                unique: true);

            // --- RLS por institucion (mismo patron que el resto del libro de vacaciones) y DML para el rol de la app. ---
            migrationBuilder.Sql("ALTER TABLE participante_proceso_colectivo ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON participante_proceso_colectivo USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON participante_proceso_colectivo TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "participante_proceso_colectivo");
        }
    }
}
