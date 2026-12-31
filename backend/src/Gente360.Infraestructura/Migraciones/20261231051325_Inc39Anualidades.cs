using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc39Anualidades : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_documento_id_institucion_id",
                table: "documento",
                columns: new[] { "id", "institucion_id" });

            migrationBuilder.CreateTable(
                name: "reconocimiento_anualidad",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    entidad = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    primer_anio = table.Column<int>(type: "integer", nullable: true),
                    desde = table.Column<DateOnly>(type: "date", nullable: true),
                    hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    cantidad = table.Column<int>(type: "integer", nullable: false),
                    rige = table.Column<DateOnly>(type: "date", nullable: false),
                    resolucion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    documento_id = table.Column<long>(type: "bigint", nullable: true),
                    observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    registrado_por = table.Column<long>(type: "bigint", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_resolucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_resolucion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reconocimiento_anualidad", x => x.id);
                    table.CheckConstraint("ck_reconocimiento_anualidad_cantidad", "cantidad BETWEEN 1 AND 60");
                    table.CheckConstraint("ck_reconocimiento_anualidad_estado", "estado IN ('Registrado','Aprobado','Rechazado','Anulado')");
                    table.CheckConstraint("ck_reconocimiento_anualidad_origen", "(origen = 'Institucion' AND primer_anio >= 1 AND entidad IS NULL AND desde IS NULL AND hasta IS NULL) OR (origen = 'OtraInstitucion' AND primer_anio IS NULL AND entidad IS NOT NULL AND desde IS NOT NULL AND hasta >= desde)");
                    table.CheckConstraint("ck_reconocimiento_anualidad_resolucion", "(estado = 'Registrado' AND resuelto_por IS NULL) OR estado = 'Anulado' OR (resuelto_por IS NOT NULL AND resuelto_por <> registrado_por)");
                    table.ForeignKey(
                        name: "FK_reconocimiento_anualidad_documento_documento_id_institucion~",
                        columns: x => new { x.documento_id, x.institucion_id },
                        principalTable: "documento",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reconocimiento_anualidad_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_reconocimiento_anualidad_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reconocimiento_anualidad_documento_id_institucion_id",
                table: "reconocimiento_anualidad",
                columns: new[] { "documento_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_reconocimiento_anualidad_institucion_id_persona_id",
                table: "reconocimiento_anualidad",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_reconocimiento_anualidad_persona_id_institucion_id",
                table: "reconocimiento_anualidad",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion. Tiene estado: SELECT/INSERT/UPDATE, sin DELETE. Permisos nuevos sin asignar a ningun rol. ---
            migrationBuilder.Sql("ALTER TABLE reconocimiento_anualidad ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON reconocimiento_anualidad USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON reconocimiento_anualidad TO gente360_app;");
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('anualidades','gestionar'),('anualidades','aprobar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso USING permiso WHERE rol_permiso.permiso_id = permiso.id AND permiso.recurso = 'anualidades';");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'anualidades';");

            migrationBuilder.DropTable(
                name: "reconocimiento_anualidad");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_documento_id_institucion_id",
                table: "documento");
        }
    }
}
