using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AsistenciaMotivo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "motivo_id",
                table: "solicitud_asistencia",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "motivo_asistencia",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    aplica_a = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_motivo_asistencia", x => x.id);
                    table.UniqueConstraint("AK_motivo_asistencia_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_motivo_asistencia_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_asistencia_motivo_id_institucion_id",
                table: "solicitud_asistencia",
                columns: new[] { "motivo_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_motivo_asistencia_institucion_id_nombre",
                table: "motivo_asistencia",
                columns: new[] { "institucion_id", "nombre" });

            migrationBuilder.AddForeignKey(
                name: "FK_solicitud_asistencia_motivo_asistencia_motivo_id_institucio~",
                table: "solicitud_asistencia",
                columns: new[] { "motivo_id", "institucion_id" },
                principalTable: "motivo_asistencia",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            // --- RLS por institucion y DML completo para el rol de la app (el catalogo no es append-only). ---
            migrationBuilder.Sql("ALTER TABLE motivo_asistencia ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON motivo_asistencia USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON motivo_asistencia TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_solicitud_asistencia_motivo_asistencia_motivo_id_institucio~",
                table: "solicitud_asistencia");

            migrationBuilder.DropTable(
                name: "motivo_asistencia");

            migrationBuilder.DropIndex(
                name: "IX_solicitud_asistencia_motivo_id_institucion_id",
                table: "solicitud_asistencia");

            migrationBuilder.DropColumn(
                name: "motivo_id",
                table: "solicitud_asistencia");
        }
    }
}
