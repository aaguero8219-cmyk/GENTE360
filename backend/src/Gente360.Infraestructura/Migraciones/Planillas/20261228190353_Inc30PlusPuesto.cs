using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc30PlusPuesto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "plus_puesto",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    plaza_id = table.Column<long>(type: "bigint", nullable: false),
                    plus_id = table.Column<long>(type: "bigint", nullable: false),
                    asignado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    asignado_por = table.Column<long>(type: "bigint", nullable: true),
                    observacion_asignacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    retirado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    retirado_por = table.Column<long>(type: "bigint", nullable: true),
                    observacion_retiro = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_plus_puesto", x => x.id);
                    table.ForeignKey(
                        name: "fk_plus_puesto_plus",
                        columns: x => new { x.plus_id, x.institucion_id },
                        principalSchema: "planilla",
                        principalTable: "plus_salarial",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_plus_puesto_plaza",
                schema: "planilla",
                table: "plus_puesto",
                columns: new[] { "institucion_id", "plaza_id" });

            migrationBuilder.CreateIndex(
                name: "IX_plus_puesto_plus_id_institucion_id",
                schema: "planilla",
                table: "plus_puesto",
                columns: new[] { "plus_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_plus_puesto_vigente",
                schema: "planilla",
                table: "plus_puesto",
                columns: new[] { "institucion_id", "plaza_id", "plus_id" },
                unique: true,
                filter: "retirado_en IS NULL");

            // Resolucion legal del puesto: FK a public.plaza compuesta (la plaza debe ser de la MISMA institucion), FK a
            // institucion como las tablas vecinas, observaciones de 1 a 1000 y que el retiro sea coherente (fecha, autor y
            // observacion juntos). Una fila cerrada es historial: no se borra (sin DELETE en el GRANT).
            migrationBuilder.Sql(@"
ALTER TABLE planilla.plus_puesto
  ADD CONSTRAINT fk_plus_puesto_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_plus_puesto_plaza FOREIGN KEY (plaza_id, institucion_id) REFERENCES public.plaza (id, institucion_id),
  ADD CONSTRAINT ck_plus_puesto_obs_asignacion CHECK (btrim(observacion_asignacion) <> '' AND char_length(observacion_asignacion) <= 1000),
  ADD CONSTRAINT ck_plus_puesto_obs_retiro CHECK (observacion_retiro IS NULL OR (btrim(observacion_retiro) <> '' AND char_length(observacion_retiro) <= 1000)),
  ADD CONSTRAINT ck_plus_puesto_retiro CHECK ((retirado_en IS NULL) = (observacion_retiro IS NULL));");

            migrationBuilder.Sql("ALTER TABLE planilla.plus_puesto ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON planilla.plus_puesto USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON planilla.plus_puesto TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "plus_puesto",
                schema: "planilla");
        }
    }
}
