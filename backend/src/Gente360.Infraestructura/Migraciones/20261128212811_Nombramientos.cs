using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Nombramientos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "nombramiento",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    puesto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    clase = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    especialidad = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    unidad_id = table.Column<long>(type: "bigint", nullable: true),
                    jornada = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    condicion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    numero_accion_personal = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    vigencia_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigencia_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nombramiento", x => x.id);
                    table.CheckConstraint("ck_nombramiento_rango", "vigencia_hasta IS NULL OR vigencia_hasta > vigencia_desde");
                    table.ForeignKey(
                        name: "FK_nombramiento_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_nombramiento_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_nombramiento_unidad_unidad_id_institucion_id",
                        columns: x => new { x.unidad_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cese",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    nombramiento_id = table.Column<long>(type: "bigint", nullable: true),
                    motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    numero_accion_personal = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cese", x => x.id);
                    table.ForeignKey(
                        name: "FK_cese_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_cese_nombramiento_nombramiento_id",
                        column: x => x.nombramiento_id,
                        principalTable: "nombramiento",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_cese_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_cese_institucion_id_persona_id",
                table: "cese",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_cese_nombramiento_id",
                table: "cese",
                column: "nombramiento_id");

            migrationBuilder.CreateIndex(
                name: "IX_cese_persona_id_institucion_id",
                table: "cese",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_nombramiento_institucion_id_persona_id_vigencia_desde",
                table: "nombramiento",
                columns: new[] { "institucion_id", "persona_id", "vigencia_desde" });

            migrationBuilder.CreateIndex(
                name: "IX_nombramiento_persona_id_institucion_id",
                table: "nombramiento",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_nombramiento_unidad_id_institucion_id",
                table: "nombramiento",
                columns: new[] { "unidad_id", "institucion_id" });

            // --- No-solapamiento (decision 11-F): un nombramiento vigente a la vez por persona. ---
            // btree_gist permite la igualdad de bigint dentro de un indice GiST junto al rango.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(@"
ALTER TABLE nombramiento ADD CONSTRAINT ex_nombramiento_sin_solape
    EXCLUDE USING gist (
        institucion_id WITH =,
        persona_id WITH =,
        daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&);");

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "nombramiento", "cese" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"
CREATE POLICY aislamiento_institucion ON {tabla}
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cese");

            migrationBuilder.DropTable(
                name: "nombramiento");
        }
    }
}
