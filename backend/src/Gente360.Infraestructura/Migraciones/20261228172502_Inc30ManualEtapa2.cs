using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc30ManualEtapa2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "es_sustitucion",
                table: "nombramiento",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ausencia_titular_plaza",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    plaza_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    desde = table.Column<DateOnly>(type: "date", nullable: false),
                    hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    motivo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    registrada_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_registro = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cerrada_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_cierre = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ausencia_titular_plaza", x => x.id);
                    table.CheckConstraint("ck_ausencia_titular_plaza_motivo", "char_length(motivo) BETWEEN 1 AND 120");
                    table.CheckConstraint("ck_ausencia_titular_plaza_rango", "hasta IS NULL OR hasta >= desde");
                    table.ForeignKey(
                        name: "FK_ausencia_titular_plaza_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ausencia_titular_plaza_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ausencia_titular_plaza_plaza_plaza_id_institucion_id",
                        columns: x => new { x.plaza_id, x.institucion_id },
                        principalTable: "plaza",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "manual_puesto_especifico",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    plaza_id = table.Column<long>(type: "bigint", nullable: false),
                    colegio_profesional = table.Column<bool>(type: "boolean", nullable: false),
                    finalizado = table.Column<bool>(type: "boolean", nullable: false),
                    finalizado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_finalizado = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    fecha_actualizacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_manual_puesto_especifico", x => x.id);
                    table.UniqueConstraint("AK_manual_puesto_especifico_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_manual_puesto_especifico_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_manual_puesto_especifico_plaza_plaza_id_institucion_id",
                        columns: x => new { x.plaza_id, x.institucion_id },
                        principalTable: "plaza",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "requisito_puesto_especifico",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    manual_puesto_especifico_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    grado_academico_id = table.Column<long>(type: "bigint", nullable: true),
                    texto = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_requisito_puesto_especifico", x => x.id);
                    table.CheckConstraint("ck_requisito_puesto_especifico_grado", "tipo = 'Academico' OR grado_academico_id IS NULL");
                    table.CheckConstraint("ck_requisito_puesto_especifico_tipo", "tipo IN ('Academico','Experiencia','Capacitacion','Legal','Otro')");
                    table.ForeignKey(
                        name: "FK_requisito_puesto_especifico_catalogo_grado_academico_grado_~",
                        columns: x => new { x.grado_academico_id, x.institucion_id },
                        principalTable: "catalogo_grado_academico",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_requisito_puesto_especifico_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_requisito_puesto_especifico_manual_puesto_especifico_manual~",
                        columns: x => new { x.manual_puesto_especifico_id, x.institucion_id },
                        principalTable: "manual_puesto_especifico",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ausencia_titular_plaza_persona_id_institucion_id",
                table: "ausencia_titular_plaza",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_ausencia_titular_plaza_plaza_id_institucion_id",
                table: "ausencia_titular_plaza",
                columns: new[] { "plaza_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_ausencia_titular_plaza_abierta",
                table: "ausencia_titular_plaza",
                columns: new[] { "institucion_id", "plaza_id" },
                unique: true,
                filter: "hasta IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_manual_puesto_especifico_plaza_id_institucion_id",
                table: "manual_puesto_especifico",
                columns: new[] { "plaza_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_manual_puesto_especifico_plaza",
                table: "manual_puesto_especifico",
                columns: new[] { "institucion_id", "plaza_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_requisito_puesto_especifico_grado_academico_id_institucion_~",
                table: "requisito_puesto_especifico",
                columns: new[] { "grado_academico_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_requisito_puesto_especifico_institucion_id",
                table: "requisito_puesto_especifico",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_requisito_puesto_especifico_manual_puesto_especifico_id_ins~",
                table: "requisito_puesto_especifico",
                columns: new[] { "manual_puesto_especifico_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_requisito_puesto_especifico_manual_puesto_especifico_id_tip~",
                table: "requisito_puesto_especifico",
                columns: new[] { "manual_puesto_especifico_id", "tipo", "orden" });

            // --- Sustitucion de titular ausente (Inc 30): el nombramiento ordinario conserva la exclusion original
            // (ahora solo entre ordinarios) y los sustitutos tienen la suya propia, de modo que un sustituto puede
            // coexistir con el titular pero no con otro sustituto. ---
            migrationBuilder.Sql("ALTER TABLE nombramiento DROP CONSTRAINT IF EXISTS ex_nombramiento_plaza_ocupacion;");
            migrationBuilder.Sql(@"
ALTER TABLE nombramiento ADD CONSTRAINT ex_nombramiento_plaza_ocupacion
    EXCLUDE USING gist (
        institucion_id WITH =,
        plaza_id WITH =,
        daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&)
    WHERE (plaza_id IS NOT NULL AND NOT es_sustitucion);");
            migrationBuilder.Sql(@"
ALTER TABLE nombramiento ADD CONSTRAINT ex_nombramiento_plaza_sustitucion
    EXCLUDE USING gist (
        institucion_id WITH =,
        plaza_id WITH =,
        daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&)
    WHERE (plaza_id IS NOT NULL AND es_sustitucion);");

            // --- RLS por institucion y DML para el rol de la app. ---
            foreach (var tabla in new[] { "ausencia_titular_plaza", "manual_puesto_especifico", "requisito_puesto_especifico" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            }
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON ausencia_titular_plaza TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON manual_puesto_especifico TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON requisito_puesto_especifico TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restaura la exclusion original (sin distincion de sustitucion). Falla si ya hay sustitutos traslapados con su titular.
            migrationBuilder.Sql("ALTER TABLE nombramiento DROP CONSTRAINT IF EXISTS ex_nombramiento_plaza_sustitucion;");
            migrationBuilder.Sql("ALTER TABLE nombramiento DROP CONSTRAINT IF EXISTS ex_nombramiento_plaza_ocupacion;");
            migrationBuilder.Sql(@"
ALTER TABLE nombramiento ADD CONSTRAINT ex_nombramiento_plaza_ocupacion
    EXCLUDE USING gist (
        institucion_id WITH =,
        plaza_id WITH =,
        daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&)
    WHERE (plaza_id IS NOT NULL);");

            migrationBuilder.DropTable(
                name: "ausencia_titular_plaza");

            migrationBuilder.DropTable(
                name: "requisito_puesto_especifico");

            migrationBuilder.DropTable(
                name: "manual_puesto_especifico");

            migrationBuilder.DropColumn(
                name: "es_sustitucion",
                table: "nombramiento");
        }
    }
}
