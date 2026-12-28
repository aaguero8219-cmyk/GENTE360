using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27SolicitudAtestado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "solicitud_carrera_atestado",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    atestado_tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    atestado_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_carrera_atestado", x => x.id);
                    table.UniqueConstraint("AK_solicitud_carrera_atestado_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_solicitud_carrera_atestado_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_carrera_atestado_solicitud_carrera_solicitud_id_i~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_carrera",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_carrera_atestado_institucion_id",
                table: "solicitud_carrera_atestado",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_carrera_atestado_solicitud_id_institucion_id",
                table: "solicitud_carrera_atestado",
                columns: new[] { "solicitud_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_solicitud_carrera_atestado",
                table: "solicitud_carrera_atestado",
                columns: new[] { "solicitud_id", "atestado_tipo", "atestado_id" },
                unique: true);

            // --- RLS por institucion y DML para el rol de la app. Hija append-only: solo SELECT/INSERT (sin UPDATE ni DELETE). ---
            migrationBuilder.Sql("ALTER TABLE solicitud_carrera_atestado ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON solicitud_carrera_atestado USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT ON solicitud_carrera_atestado TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "solicitud_carrera_atestado");
        }
    }
}
