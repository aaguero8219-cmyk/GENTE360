using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Atestados : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "capacitacion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nombre = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    entidad_organizadora = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    modalidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    horas = table.Column<decimal>(type: "numeric(7,1)", precision: 7, scale: 1, nullable: false),
                    fecha_inicio = table.Column<DateOnly>(type: "date", nullable: false),
                    fecha_fin = table.Column<DateOnly>(type: "date", nullable: true),
                    area_tematica = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    financiamiento_institucional = table.Column<bool>(type: "boolean", nullable: false),
                    certificado = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    estado_verificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_capacitacion", x => x.id);
                    table.CheckConstraint("ck_capacitacion_fechas", "fecha_fin IS NULL OR fecha_fin >= fecha_inicio");
                    table.CheckConstraint("ck_capacitacion_horas", "horas > 0");
                    table.ForeignKey(
                        name: "FK_capacitacion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_capacitacion_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "certificacion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nombre = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    entidad_emisora = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    numero_certificado = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    fecha_emision = table.Column<DateOnly>(type: "date", nullable: true),
                    fecha_vencimiento = table.Column<DateOnly>(type: "date", nullable: true),
                    enlace_verificacion_emisor = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    estado_verificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_certificacion", x => x.id);
                    table.ForeignKey(
                        name: "FK_certificacion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_certificacion_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "experiencia_laboral",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    empleador = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    interna = table.Column<bool>(type: "boolean", nullable: false),
                    sector_publico = table.Column<bool>(type: "boolean", nullable: false),
                    puesto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_inicio = table.Column<DateOnly>(type: "date", nullable: false),
                    fecha_fin = table.Column<DateOnly>(type: "date", nullable: true),
                    descripcion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    constancia = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    estado_verificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_experiencia_laboral", x => x.id);
                    table.ForeignKey(
                        name: "FK_experiencia_laboral_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_experiencia_laboral_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "grado_academico",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nivel_academico_id = table.Column<long>(type: "bigint", nullable: false),
                    institucion_educativa_id = table.Column<long>(type: "bigint", nullable: false),
                    pais_id = table.Column<long>(type: "bigint", nullable: true),
                    carrera = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    enfasis = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    fecha_obtencion = table.Column<DateOnly>(type: "date", nullable: false),
                    numero_titulo_registro = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    reconocimiento_equiparacion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    incorporacion_colegio = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    estado_verificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_grado_academico", x => x.id);
                    table.ForeignKey(
                        name: "FK_grado_academico_institucion_educativa_institucion_educativa~",
                        column: x => x.institucion_educativa_id,
                        principalTable: "institucion_educativa",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_grado_academico_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_grado_academico_nivel_academico_nivel_academico_id",
                        column: x => x.nivel_academico_id,
                        principalTable: "nivel_academico",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_grado_academico_pais_pais_id",
                        column: x => x.pais_id,
                        principalTable: "pais",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_grado_academico_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "idioma",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    nivel = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    constancia = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    colegio = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    numero_carne = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    estado_colegiatura = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    fecha_vencimiento_colegiatura = table.Column<DateOnly>(type: "date", nullable: true),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    estado_verificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_idioma", x => x.id);
                    table.ForeignKey(
                        name: "FK_idioma_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_idioma_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_capacitacion_institucion_id_persona_id",
                table: "capacitacion",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_capacitacion_persona_id_institucion_id",
                table: "capacitacion",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_certificacion_institucion_id_persona_id",
                table: "certificacion",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_certificacion_persona_id_institucion_id",
                table: "certificacion",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_experiencia_laboral_institucion_id_persona_id",
                table: "experiencia_laboral",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_experiencia_laboral_persona_id_institucion_id",
                table: "experiencia_laboral",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_grado_academico_institucion_educativa_id",
                table: "grado_academico",
                column: "institucion_educativa_id");

            migrationBuilder.CreateIndex(
                name: "IX_grado_academico_institucion_id_persona_id",
                table: "grado_academico",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_grado_academico_nivel_academico_id",
                table: "grado_academico",
                column: "nivel_academico_id");

            migrationBuilder.CreateIndex(
                name: "IX_grado_academico_pais_id",
                table: "grado_academico",
                column: "pais_id");

            migrationBuilder.CreateIndex(
                name: "IX_grado_academico_persona_id_institucion_id",
                table: "grado_academico",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_idioma_institucion_id_persona_id",
                table: "idioma",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_idioma_persona_id_institucion_id",
                table: "idioma",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "grado_academico", "certificacion", "capacitacion", "experiencia_laboral", "idioma" })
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
                name: "capacitacion");

            migrationBuilder.DropTable(
                name: "certificacion");

            migrationBuilder.DropTable(
                name: "experiencia_laboral");

            migrationBuilder.DropTable(
                name: "grado_academico");

            migrationBuilder.DropTable(
                name: "idioma");
        }
    }
}
