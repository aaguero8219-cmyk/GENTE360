using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AsistenciaSitioTrabajo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sitio_trabajo",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    latitud = table.Column<double>(type: "double precision", nullable: false),
                    longitud = table.Column<double>(type: "double precision", nullable: false),
                    radio_metros = table.Column<int>(type: "integer", nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sitio_trabajo", x => x.id);
                    table.UniqueConstraint("AK_sitio_trabajo_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_sitio_trabajo_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "asignacion_sitio",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    sitio_trabajo_id = table.Column<long>(type: "bigint", nullable: false),
                    unidad_id = table.Column<long>(type: "bigint", nullable: true),
                    persona_id = table.Column<long>(type: "bigint", nullable: true),
                    vigencia_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigencia_hasta = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_asignacion_sitio", x => x.id);
                    table.ForeignKey(
                        name: "FK_asignacion_sitio_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_asignacion_sitio_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_asignacion_sitio_sitio_trabajo_sitio_trabajo_id_institucion~",
                        columns: x => new { x.sitio_trabajo_id, x.institucion_id },
                        principalTable: "sitio_trabajo",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_asignacion_sitio_unidad_unidad_id_institucion_id",
                        columns: x => new { x.unidad_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_asignacion_sitio_institucion_id_persona_id_vigencia_desde",
                table: "asignacion_sitio",
                columns: new[] { "institucion_id", "persona_id", "vigencia_desde" });

            migrationBuilder.CreateIndex(
                name: "IX_asignacion_sitio_institucion_id_unidad_id_vigencia_desde",
                table: "asignacion_sitio",
                columns: new[] { "institucion_id", "unidad_id", "vigencia_desde" });

            migrationBuilder.CreateIndex(
                name: "IX_asignacion_sitio_persona_id_institucion_id",
                table: "asignacion_sitio",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_asignacion_sitio_sitio_trabajo_id_institucion_id",
                table: "asignacion_sitio",
                columns: new[] { "sitio_trabajo_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_asignacion_sitio_unidad_id_institucion_id",
                table: "asignacion_sitio",
                columns: new[] { "unidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_sitio_trabajo_institucion_id_nombre",
                table: "sitio_trabajo",
                columns: new[] { "institucion_id", "nombre" });

            // --- RLS por institucion y DML para el rol de la app. ---
            foreach (var tabla in new[] { "sitio_trabajo", "asignacion_sitio" })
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
                name: "asignacion_sitio");

            migrationBuilder.DropTable(
                name: "sitio_trabajo");
        }
    }
}
