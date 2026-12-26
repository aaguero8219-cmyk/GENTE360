using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27Recurso : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "recurso_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    plazo = table.Column<DateOnly>(type: "date", nullable: false),
                    resultado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    extemporaneo = table.Column<bool>(type: "boolean", nullable: false),
                    motivo = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    resolutor_id = table.Column<long>(type: "bigint", nullable: true),
                    fundamento = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    fecha_resultado = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recurso_carrera", x => x.id);
                    table.UniqueConstraint("AK_recurso_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_recurso_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_recurso_carrera_solicitud_carrera_solicitud_id_institucion_~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_carrera",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_recurso_carrera_institucion_id",
                table: "recurso_carrera",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_recurso_carrera_solicitud_id_institucion_id",
                table: "recurso_carrera",
                columns: new[] { "solicitud_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_recurso_carrera_solicitud",
                table: "recurso_carrera",
                column: "solicitud_id",
                unique: true);

            // --- RLS por institucion y DML para el rol de la app. Tiene estado (Resultado): SELECT/INSERT/UPDATE, sin DELETE. ---
            migrationBuilder.Sql("ALTER TABLE recurso_carrera ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON recurso_carrera USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON recurso_carrera TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recurso_carrera");
        }
    }
}
