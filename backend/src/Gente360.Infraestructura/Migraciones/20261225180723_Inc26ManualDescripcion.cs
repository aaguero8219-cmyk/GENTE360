using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc26ManualDescripcion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "descripcion_puesto",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    clase_puesto_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    codigo_clase = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    proposito = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    resultados_esperados = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    impacto_gestion = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    relaciones_trabajo = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    activos_equipo_materiales = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    independencia_funcional = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    supervision_ejercida = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    medio_ambiente = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    exigencias_fisicas = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    catalogo_grado_academico_id = table.Column<long>(type: "bigint", nullable: true),
                    poliza_fidelidad = table.Column<bool>(type: "boolean", nullable: false),
                    personal_a_cargo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    categoria = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    observacion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    creado_por = table.Column<long>(type: "bigint", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    aprobado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_aprobacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_descripcion_puesto", x => x.id);
                    table.UniqueConstraint("AK_descripcion_puesto_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_descripcion_puesto_catalogo_grado_academico_catalogo_grado_~",
                        columns: x => new { x.catalogo_grado_academico_id, x.institucion_id },
                        principalTable: "catalogo_grado_academico",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_descripcion_puesto_clase_puesto_clase_puesto_id_institucion~",
                        columns: x => new { x.clase_puesto_id, x.institucion_id },
                        principalTable: "clase_puesto",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_descripcion_puesto_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "item_descripcion_puesto",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    descripcion_puesto_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    texto = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_item_descripcion_puesto", x => x.id);
                    table.ForeignKey(
                        name: "FK_item_descripcion_puesto_descripcion_puesto_descripcion_pues~",
                        columns: x => new { x.descripcion_puesto_id, x.institucion_id },
                        principalTable: "descripcion_puesto",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_item_descripcion_puesto_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_descripcion_puesto_catalogo_grado_academico_id_institucion_~",
                table: "descripcion_puesto",
                columns: new[] { "catalogo_grado_academico_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_descripcion_puesto_clase_puesto_id_institucion_id",
                table: "descripcion_puesto",
                columns: new[] { "clase_puesto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_descripcion_puesto_abierta",
                table: "descripcion_puesto",
                columns: new[] { "institucion_id", "clase_puesto_id" },
                unique: true,
                filter: "estado IN ('Borrador','Pendiente','Devuelto')");

            migrationBuilder.CreateIndex(
                name: "ux_descripcion_puesto_version",
                table: "descripcion_puesto",
                columns: new[] { "institucion_id", "clase_puesto_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_descripcion_puesto_vigente",
                table: "descripcion_puesto",
                columns: new[] { "institucion_id", "clase_puesto_id" },
                unique: true,
                filter: "estado = 'Vigente'");

            migrationBuilder.CreateIndex(
                name: "IX_item_descripcion_puesto_descripcion_puesto_id_institucion_id",
                table: "item_descripcion_puesto",
                columns: new[] { "descripcion_puesto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_item_descripcion_puesto_descripcion_puesto_id_tipo_orden",
                table: "item_descripcion_puesto",
                columns: new[] { "descripcion_puesto_id", "tipo", "orden" });

            migrationBuilder.CreateIndex(
                name: "IX_item_descripcion_puesto_institucion_id",
                table: "item_descripcion_puesto",
                column: "institucion_id");

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "descripcion_puesto", "item_descripcion_puesto" })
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
                name: "item_descripcion_puesto");

            migrationBuilder.DropTable(
                name: "descripcion_puesto");
        }
    }
}
