using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc21SnapshotCadena : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "snapshot_cadena_aprobacion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    entidad_tipo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    entidad_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha_resolucion = table.Column<DateOnly>(type: "date", nullable: false),
                    cadena_json = table.Column<string>(type: "text", nullable: false),
                    registrado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_snapshot_cadena_aprobacion", x => x.id);
                    table.UniqueConstraint("AK_snapshot_cadena_aprobacion_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_snapshot_cadena_aprobacion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_snapshot_cadena_aprobacion_institucion_id_entidad_tipo_enti~",
                table: "snapshot_cadena_aprobacion",
                columns: new[] { "institucion_id", "entidad_tipo", "entidad_id" });

            // --- RLS por institucion. APPEND-ONLY: la app solo puede SELECT/INSERT (es una foto de auditoria inmutable). ---
            migrationBuilder.Sql("ALTER TABLE snapshot_cadena_aprobacion ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON snapshot_cadena_aprobacion USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT ON snapshot_cadena_aprobacion TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "snapshot_cadena_aprobacion");
        }
    }
}
