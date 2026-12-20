using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc20Clasificacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "actividad",
                table: "plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "categoria_salarial_id",
                table: "plaza",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "clase_de_puesto_id",
                table: "plaza",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "especialidad_id",
                table: "plaza",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fuente_financiamiento",
                table: "plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "programa",
                table: "plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subpartida",
                table: "plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subprograma",
                table: "plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "actividad",
                table: "movimiento_plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "categoria_salarial_id",
                table: "movimiento_plaza",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "clase_de_puesto_id",
                table: "movimiento_plaza",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "especialidad_id",
                table: "movimiento_plaza",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fuente_financiamiento",
                table: "movimiento_plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "programa",
                table: "movimiento_plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subpartida",
                table: "movimiento_plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subprograma",
                table: "movimiento_plaza",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "categoria_salarial_id",
                table: "clase_puesto",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "clase_ancha_padre_id",
                table: "clase_puesto",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "es_clase_ancha",
                table: "clase_puesto",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "estrato",
                table: "clase_puesto",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "fuente_normativa",
                table: "clase_puesto",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "nivel_numerico",
                table: "clase_puesto",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "regimen",
                table: "clase_puesto",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "ServicioCivil");

            migrationBuilder.AddColumn<string>(
                name: "subnivel",
                table: "clase_puesto",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "vigente_desde",
                table: "clase_puesto",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<DateOnly>(
                name: "vigente_hasta",
                table: "clase_puesto",
                type: "date",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_clase_puesto_id_institucion_id",
                table: "clase_puesto",
                columns: new[] { "id", "institucion_id" });

            migrationBuilder.CreateTable(
                name: "categoria_salarial",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo_categoria = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nivel_salarial = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    salario_base = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    monto_global = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    resolucion_escala = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_categoria_salarial", x => x.id);
                    table.UniqueConstraint("AK_categoria_salarial_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_categoria_salarial_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "especialidad_puesto",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    clase_de_puesto_id = table.Column<long>(type: "bigint", nullable: true),
                    requisitos_academicos = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    colegio_profesional_requerido = table.Column<bool>(type: "boolean", nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_especialidad_puesto", x => x.id);
                    table.UniqueConstraint("AK_especialidad_puesto_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_especialidad_puesto_clase_puesto_clase_de_puesto_id_institu~",
                        columns: x => new { x.clase_de_puesto_id, x.institucion_id },
                        principalTable: "clase_puesto",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_especialidad_puesto_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_plaza_categoria_salarial_id_institucion_id",
                table: "plaza",
                columns: new[] { "categoria_salarial_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_plaza_clase_de_puesto_id_institucion_id",
                table: "plaza",
                columns: new[] { "clase_de_puesto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_plaza_especialidad_id_institucion_id",
                table: "plaza",
                columns: new[] { "especialidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_movimiento_plaza_categoria_salarial_id_institucion_id",
                table: "movimiento_plaza",
                columns: new[] { "categoria_salarial_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_movimiento_plaza_clase_de_puesto_id_institucion_id",
                table: "movimiento_plaza",
                columns: new[] { "clase_de_puesto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_movimiento_plaza_especialidad_id_institucion_id",
                table: "movimiento_plaza",
                columns: new[] { "especialidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_clase_puesto_categoria_salarial_id_institucion_id",
                table: "clase_puesto",
                columns: new[] { "categoria_salarial_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_clase_puesto_clase_ancha_padre_id_institucion_id",
                table: "clase_puesto",
                columns: new[] { "clase_ancha_padre_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_categoria_salarial_institucion_id_codigo_categoria",
                table: "categoria_salarial",
                columns: new[] { "institucion_id", "codigo_categoria" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_especialidad_puesto_clase_de_puesto_id_institucion_id",
                table: "especialidad_puesto",
                columns: new[] { "clase_de_puesto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_especialidad_puesto_institucion_id_codigo",
                table: "especialidad_puesto",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_clase_puesto_categoria_salarial_categoria_salarial_id_insti~",
                table: "clase_puesto",
                columns: new[] { "categoria_salarial_id", "institucion_id" },
                principalTable: "categoria_salarial",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_clase_puesto_clase_puesto_clase_ancha_padre_id_institucion_~",
                table: "clase_puesto",
                columns: new[] { "clase_ancha_padre_id", "institucion_id" },
                principalTable: "clase_puesto",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_movimiento_plaza_categoria_salarial_categoria_salarial_id_i~",
                table: "movimiento_plaza",
                columns: new[] { "categoria_salarial_id", "institucion_id" },
                principalTable: "categoria_salarial",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_movimiento_plaza_clase_puesto_clase_de_puesto_id_institucio~",
                table: "movimiento_plaza",
                columns: new[] { "clase_de_puesto_id", "institucion_id" },
                principalTable: "clase_puesto",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_movimiento_plaza_especialidad_puesto_especialidad_id_instit~",
                table: "movimiento_plaza",
                columns: new[] { "especialidad_id", "institucion_id" },
                principalTable: "especialidad_puesto",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_plaza_categoria_salarial_categoria_salarial_id_institucion_~",
                table: "plaza",
                columns: new[] { "categoria_salarial_id", "institucion_id" },
                principalTable: "categoria_salarial",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_plaza_clase_puesto_clase_de_puesto_id_institucion_id",
                table: "plaza",
                columns: new[] { "clase_de_puesto_id", "institucion_id" },
                principalTable: "clase_puesto",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_plaza_especialidad_puesto_especialidad_id_institucion_id",
                table: "plaza",
                columns: new[] { "especialidad_id", "institucion_id" },
                principalTable: "especialidad_puesto",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            // clase_puesto ya tiene su politica y GRANT desde la migracion Catalogos.
            foreach (var tabla in new[] { "especialidad_puesto", "categoria_salarial" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_clase_puesto_categoria_salarial_categoria_salarial_id_insti~",
                table: "clase_puesto");

            migrationBuilder.DropForeignKey(
                name: "FK_clase_puesto_clase_puesto_clase_ancha_padre_id_institucion_~",
                table: "clase_puesto");

            migrationBuilder.DropForeignKey(
                name: "FK_movimiento_plaza_categoria_salarial_categoria_salarial_id_i~",
                table: "movimiento_plaza");

            migrationBuilder.DropForeignKey(
                name: "FK_movimiento_plaza_clase_puesto_clase_de_puesto_id_institucio~",
                table: "movimiento_plaza");

            migrationBuilder.DropForeignKey(
                name: "FK_movimiento_plaza_especialidad_puesto_especialidad_id_instit~",
                table: "movimiento_plaza");

            migrationBuilder.DropForeignKey(
                name: "FK_plaza_categoria_salarial_categoria_salarial_id_institucion_~",
                table: "plaza");

            migrationBuilder.DropForeignKey(
                name: "FK_plaza_clase_puesto_clase_de_puesto_id_institucion_id",
                table: "plaza");

            migrationBuilder.DropForeignKey(
                name: "FK_plaza_especialidad_puesto_especialidad_id_institucion_id",
                table: "plaza");

            migrationBuilder.DropTable(
                name: "categoria_salarial");

            migrationBuilder.DropTable(
                name: "especialidad_puesto");

            migrationBuilder.DropIndex(
                name: "IX_plaza_categoria_salarial_id_institucion_id",
                table: "plaza");

            migrationBuilder.DropIndex(
                name: "IX_plaza_clase_de_puesto_id_institucion_id",
                table: "plaza");

            migrationBuilder.DropIndex(
                name: "IX_plaza_especialidad_id_institucion_id",
                table: "plaza");

            migrationBuilder.DropIndex(
                name: "IX_movimiento_plaza_categoria_salarial_id_institucion_id",
                table: "movimiento_plaza");

            migrationBuilder.DropIndex(
                name: "IX_movimiento_plaza_clase_de_puesto_id_institucion_id",
                table: "movimiento_plaza");

            migrationBuilder.DropIndex(
                name: "IX_movimiento_plaza_especialidad_id_institucion_id",
                table: "movimiento_plaza");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_clase_puesto_id_institucion_id",
                table: "clase_puesto");

            migrationBuilder.DropIndex(
                name: "IX_clase_puesto_categoria_salarial_id_institucion_id",
                table: "clase_puesto");

            migrationBuilder.DropIndex(
                name: "IX_clase_puesto_clase_ancha_padre_id_institucion_id",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "actividad",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "categoria_salarial_id",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "clase_de_puesto_id",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "especialidad_id",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "fuente_financiamiento",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "programa",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "subpartida",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "subprograma",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "actividad",
                table: "movimiento_plaza");

            migrationBuilder.DropColumn(
                name: "categoria_salarial_id",
                table: "movimiento_plaza");

            migrationBuilder.DropColumn(
                name: "clase_de_puesto_id",
                table: "movimiento_plaza");

            migrationBuilder.DropColumn(
                name: "especialidad_id",
                table: "movimiento_plaza");

            migrationBuilder.DropColumn(
                name: "fuente_financiamiento",
                table: "movimiento_plaza");

            migrationBuilder.DropColumn(
                name: "programa",
                table: "movimiento_plaza");

            migrationBuilder.DropColumn(
                name: "subpartida",
                table: "movimiento_plaza");

            migrationBuilder.DropColumn(
                name: "subprograma",
                table: "movimiento_plaza");

            migrationBuilder.DropColumn(
                name: "categoria_salarial_id",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "clase_ancha_padre_id",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "es_clase_ancha",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "estrato",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "fuente_normativa",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "nivel_numerico",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "regimen",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "subnivel",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "vigente_desde",
                table: "clase_puesto");

            migrationBuilder.DropColumn(
                name: "vigente_hasta",
                table: "clase_puesto");
        }
    }
}
