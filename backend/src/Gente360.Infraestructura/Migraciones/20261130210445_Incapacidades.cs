using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Incapacidades : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_periodo_no_computable_tipo",
                table: "periodo_no_computable");

            migrationBuilder.CreateTable(
                name: "tipo_incapacidad",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    emisora = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    porcentaje_subsidio = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    dias_complemento = table.Column<int>(type: "integer", nullable: true),
                    cuenta_antiguedad = table.Column<bool>(type: "boolean", nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_incapacidad", x => x.id);
                    table.UniqueConstraint("AK_tipo_incapacidad_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_tipo_incapacidad_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "incapacidad",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_incapacidad_id = table.Column<long>(type: "bigint", nullable: false),
                    boleta = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    fecha_inicio = table.Column<DateOnly>(type: "date", nullable: false),
                    fecha_fin = table.Column<DateOnly>(type: "date", nullable: false),
                    dias = table.Column<int>(type: "integer", nullable: false),
                    diagnostico = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    incapacidad_origen_id = table.Column<long>(type: "bigint", nullable: true),
                    observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    creado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    anulada_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_anulacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_anulacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    periodo_no_computable_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_incapacidad", x => x.id);
                    table.ForeignKey(
                        name: "FK_incapacidad_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_incapacidad_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_incapacidad_tipo_incapacidad_tipo_incapacidad_id_institucio~",
                        columns: x => new { x.tipo_incapacidad_id, x.institucion_id },
                        principalTable: "tipo_incapacidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_periodo_no_computable_tipo",
                table: "periodo_no_computable",
                sql: "tipo IN ('licencia_sin_goce','incapacidad')");

            migrationBuilder.CreateIndex(
                name: "IX_incapacidad_institucion_id_persona_id",
                table: "incapacidad",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_incapacidad_persona_id_institucion_id",
                table: "incapacidad",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_incapacidad_tipo_incapacidad_id_institucion_id",
                table: "incapacidad",
                columns: new[] { "tipo_incapacidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tipo_incapacidad_institucion_id_codigo",
                table: "tipo_incapacidad",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "tipo_incapacidad", "incapacidad" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('incapacidades','configurar'),('incapacidades','registrar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'incapacidades' AND accion IN ('configurar','registrar'));");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'incapacidades' AND accion IN ('configurar','registrar');");
            // El CHECK original no admite 'incapacidad': se retiran esas filas antes de restaurarlo.
            migrationBuilder.Sql("DELETE FROM periodo_no_computable WHERE tipo = 'incapacidad';");
            migrationBuilder.DropTable(
                name: "incapacidad");

            migrationBuilder.DropTable(
                name: "tipo_incapacidad");

            migrationBuilder.DropCheckConstraint(
                name: "ck_periodo_no_computable_tipo",
                table: "periodo_no_computable");

            migrationBuilder.AddCheckConstraint(
                name: "ck_periodo_no_computable_tipo",
                table: "periodo_no_computable",
                sql: "tipo IN ('licencia_sin_goce')");
        }
    }
}
