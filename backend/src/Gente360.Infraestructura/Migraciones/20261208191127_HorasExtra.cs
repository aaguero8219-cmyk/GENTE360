using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class HorasExtra : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "solicitud_hora_extra",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    unidad_id = table.Column<long>(type: "bigint", nullable: true),
                    proponente_persona_id = table.Column<long>(type: "bigint", nullable: false),
                    justificacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    nivel_actual = table.Column<int>(type: "integer", nullable: false),
                    total_horas = table.Column<decimal>(type: "numeric(8,2)", nullable: false),
                    costo_estimado_total = table.Column<decimal>(type: "numeric(14,2)", nullable: false),
                    salario_base_snapshot = table.Column<decimal>(type: "numeric(14,2)", nullable: false),
                    divisor_snapshot = table.Column<int>(type: "integer", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_hora_extra", x => x.id);
                    table.UniqueConstraint("AK_solicitud_hora_extra_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_solicitud_hora_extra_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_hora_extra_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_solicitud_hora_extra_persona_proponente_persona_id_instituc~",
                        columns: x => new { x.proponente_persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_solicitud_hora_extra_unidad_unidad_id_institucion_id",
                        columns: x => new { x.unidad_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tipo_aprobacion_horas_extra",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_aprobacion_horas_extra", x => x.id);
                    table.UniqueConstraint("AK_tipo_aprobacion_horas_extra_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_tipo_aprobacion_horas_extra_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "aprobacion_hora_extra",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    aprobador_persona_id = table.Column<long>(type: "bigint", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_aprobacion_hora_extra", x => x.id);
                    table.ForeignKey(
                        name: "FK_aprobacion_hora_extra_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_aprobacion_hora_extra_persona_aprobador_persona_id_instituc~",
                        columns: x => new { x.aprobador_persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_aprobacion_hora_extra_solicitud_hora_extra_solicitud_id_ins~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_hora_extra",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "detalle_hora_extra",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    horas = table.Column<decimal>(type: "numeric(6,2)", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    factor_aplicado = table.Column<decimal>(type: "numeric(6,3)", nullable: false),
                    costo_estimado = table.Column<decimal>(type: "numeric(14,2)", nullable: false),
                    excede_tope = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_detalle_hora_extra", x => x.id);
                    table.ForeignKey(
                        name: "FK_detalle_hora_extra_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_detalle_hora_extra_solicitud_hora_extra_solicitud_id_instit~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_hora_extra",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "parametros_hora_extra",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    divisor_horas = table.Column<int>(type: "integer", nullable: false),
                    factor_ordinaria = table.Column<decimal>(type: "numeric(6,3)", nullable: false),
                    factor_feriado_descanso = table.Column<decimal>(type: "numeric(6,3)", nullable: false),
                    tope_horas_dia = table.Column<int>(type: "integer", nullable: false),
                    tipo_aprobacion_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parametros_hora_extra", x => x.id);
                    table.ForeignKey(
                        name: "FK_parametros_hora_extra_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_parametros_hora_extra_tipo_aprobacion_horas_extra_tipo_apro~",
                        columns: x => new { x.tipo_aprobacion_id, x.institucion_id },
                        principalTable: "tipo_aprobacion_horas_extra",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "paso_aprobacion_horas_extra",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_aprobacion_id = table.Column<long>(type: "bigint", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    aprobador_persona_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paso_aprobacion_horas_extra", x => x.id);
                    table.ForeignKey(
                        name: "FK_paso_aprobacion_horas_extra_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_paso_aprobacion_horas_extra_persona_aprobador_persona_id_in~",
                        columns: x => new { x.aprobador_persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_paso_aprobacion_horas_extra_tipo_aprobacion_horas_extra_tip~",
                        columns: x => new { x.tipo_aprobacion_id, x.institucion_id },
                        principalTable: "tipo_aprobacion_horas_extra",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_aprob_he_sol_inst_orden_aprobador",
                table: "aprobacion_hora_extra",
                columns: new[] { "solicitud_id", "institucion_id", "orden", "aprobador_persona_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_hora_extra_aprobador_persona_id_institucion_id",
                table: "aprobacion_hora_extra",
                columns: new[] { "aprobador_persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_hora_extra_institucion_id",
                table: "aprobacion_hora_extra",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_detalle_he_sol_inst_fecha",
                table: "detalle_hora_extra",
                columns: new[] { "solicitud_id", "institucion_id", "fecha" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_detalle_hora_extra_institucion_id",
                table: "detalle_hora_extra",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_parametros_hora_extra_institucion_id",
                table: "parametros_hora_extra",
                column: "institucion_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parametros_hora_extra_tipo_aprobacion_id_institucion_id",
                table: "parametros_hora_extra",
                columns: new[] { "tipo_aprobacion_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_paso_aprob_he_inst_orden_aprobador",
                table: "paso_aprobacion_horas_extra",
                columns: new[] { "tipo_aprobacion_id", "institucion_id", "orden", "aprobador_persona_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_paso_aprobacion_horas_extra_aprobador_persona_id_institucio~",
                table: "paso_aprobacion_horas_extra",
                columns: new[] { "aprobador_persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_paso_aprobacion_horas_extra_institucion_id",
                table: "paso_aprobacion_horas_extra",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_hora_extra_institucion_id_estado",
                table: "solicitud_hora_extra",
                columns: new[] { "institucion_id", "estado" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_hora_extra_persona_id_institucion_id",
                table: "solicitud_hora_extra",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_hora_extra_proponente_persona_id_institucion_id",
                table: "solicitud_hora_extra",
                columns: new[] { "proponente_persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_hora_extra_unidad_id_institucion_id",
                table: "solicitud_hora_extra",
                columns: new[] { "unidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tipo_aprobacion_horas_extra_institucion_id_codigo",
                table: "tipo_aprobacion_horas_extra",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "parametros_hora_extra", "tipo_aprobacion_horas_extra", "paso_aprobacion_horas_extra", "solicitud_hora_extra", "detalle_hora_extra", "aprobacion_hora_extra" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('horas-extra','configurar') ON CONFLICT (recurso, accion) DO NOTHING;");
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('horas-extra','ver') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'horas-extra' AND accion IN ('configurar','ver'));");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'horas-extra' AND accion IN ('configurar','ver');");
            migrationBuilder.DropTable(
                name: "aprobacion_hora_extra");

            migrationBuilder.DropTable(
                name: "detalle_hora_extra");

            migrationBuilder.DropTable(
                name: "parametros_hora_extra");

            migrationBuilder.DropTable(
                name: "paso_aprobacion_horas_extra");

            migrationBuilder.DropTable(
                name: "solicitud_hora_extra");

            migrationBuilder.DropTable(
                name: "tipo_aprobacion_horas_extra");
        }
    }
}
