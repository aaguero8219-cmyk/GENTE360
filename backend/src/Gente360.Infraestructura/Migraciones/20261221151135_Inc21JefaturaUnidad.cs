using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc21JefaturaUnidad : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "jefatura_unidad",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    unidad_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    vigencia_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigencia_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    observacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    registrado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jefatura_unidad", x => x.id);
                    table.UniqueConstraint("AK_jefatura_unidad_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.CheckConstraint("ck_jefatura_unidad_rango", "vigencia_hasta IS NULL OR vigencia_hasta > vigencia_desde");
                    table.ForeignKey(
                        name: "FK_jefatura_unidad_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_jefatura_unidad_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_jefatura_unidad_unidad_unidad_id_institucion_id",
                        columns: x => new { x.unidad_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_jefatura_unidad_institucion_id_unidad_id_vigencia_desde",
                table: "jefatura_unidad",
                columns: new[] { "institucion_id", "unidad_id", "vigencia_desde" });

            migrationBuilder.CreateIndex(
                name: "IX_jefatura_unidad_persona_id_institucion_id",
                table: "jefatura_unidad",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_jefatura_unidad_unidad_id_institucion_id",
                table: "jefatura_unidad",
                columns: new[] { "unidad_id", "institucion_id" });

            // --- No-solapamiento: una jefatura vigente a la vez por unidad (mismo patron que nombramiento). ---
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(@"
ALTER TABLE jefatura_unidad ADD CONSTRAINT ex_jefatura_unidad_sin_solape
    EXCLUDE USING gist (
        institucion_id WITH =,
        unidad_id WITH =,
        daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&);");

            // --- RLS por institucion y DML para el rol de la app. ---
            foreach (var tabla in new[] { "jefatura_unidad" })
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
                name: "jefatura_unidad");
        }
    }
}
