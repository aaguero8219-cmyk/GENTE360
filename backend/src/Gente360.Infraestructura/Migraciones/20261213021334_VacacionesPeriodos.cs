using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class VacacionesPeriodos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "dias_habiles",
                table: "solicitud_vacaciones",
                type: "numeric(5,1)",
                precision: 5,
                scale: 1,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<long>(
                name: "boleta_madre_id",
                table: "solicitud_vacaciones",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "proceso_colectivo_id",
                table: "solicitud_vacaciones",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "tipo",
                table: "solicitud_vacaciones",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_solicitud_vacaciones_id_institucion_id",
                table: "solicitud_vacaciones",
                columns: new[] { "id", "institucion_id" });

            migrationBuilder.CreateTable(
                name: "periodo_vacaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    anio_ordinal = table.Column<int>(type: "integer", nullable: false),
                    fecha_inicio = table.Column<DateOnly>(type: "date", nullable: false),
                    fecha_fin = table.Column<DateOnly>(type: "date", nullable: true),
                    devengado = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    cerrado = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_periodo_vacaciones", x => x.id);
                    table.UniqueConstraint("AK_periodo_vacaciones_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_periodo_vacaciones_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_periodo_vacaciones_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "proceso_colectivo_vacaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    estado = table.Column<int>(type: "integer", nullable: false),
                    generado_por = table.Column<long>(type: "bigint", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    aprobado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_resolucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_proceso_colectivo_vacaciones", x => x.id);
                    table.UniqueConstraint("AK_proceso_colectivo_vacaciones_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_proceso_colectivo_vacaciones_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "dia_vacaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    fraccion = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: false),
                    periodo_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dia_vacaciones", x => x.id);
                    table.ForeignKey(
                        name: "FK_dia_vacaciones_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_dia_vacaciones_periodo_vacaciones_periodo_id_institucion_id",
                        columns: x => new { x.periodo_id, x.institucion_id },
                        principalTable: "periodo_vacaciones",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dia_vacaciones_solicitud_vacaciones_solicitud_id_institucio~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_vacaciones",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "movimiento_vacaciones",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    periodo_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<int>(type: "integer", nullable: false),
                    dias = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    anulado = table.Column<bool>(type: "boolean", nullable: false),
                    fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movimiento_vacaciones", x => x.id);
                    table.ForeignKey(
                        name: "FK_movimiento_vacaciones_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_movimiento_vacaciones_periodo_vacaciones_periodo_id_institu~",
                        columns: x => new { x.periodo_id, x.institucion_id },
                        principalTable: "periodo_vacaciones",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_movimiento_vacaciones_solicitud_vacaciones_solicitud_id_ins~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_vacaciones",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tramo_proceso_colectivo",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    proceso_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    fecha_hasta = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tramo_proceso_colectivo", x => x.id);
                    table.ForeignKey(
                        name: "FK_tramo_proceso_colectivo_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_tramo_proceso_colectivo_proceso_colectivo_vacaciones_proces~",
                        columns: x => new { x.proceso_id, x.institucion_id },
                        principalTable: "proceso_colectivo_vacaciones",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_vacaciones_boleta_madre_id_institucion_id",
                table: "solicitud_vacaciones",
                columns: new[] { "boleta_madre_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_vacaciones_proceso_colectivo_id_institucion_id",
                table: "solicitud_vacaciones",
                columns: new[] { "proceso_colectivo_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dia_vacaciones_institucion_id",
                table: "dia_vacaciones",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_dia_vacaciones_periodo_id_institucion_id",
                table: "dia_vacaciones",
                columns: new[] { "periodo_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dia_vacaciones_solicitud_id_fecha_periodo_id",
                table: "dia_vacaciones",
                columns: new[] { "solicitud_id", "fecha", "periodo_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dia_vacaciones_solicitud_id_institucion_id",
                table: "dia_vacaciones",
                columns: new[] { "solicitud_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_movimiento_vacaciones_institucion_id_periodo_id",
                table: "movimiento_vacaciones",
                columns: new[] { "institucion_id", "periodo_id" });

            migrationBuilder.CreateIndex(
                name: "IX_movimiento_vacaciones_periodo_id_institucion_id",
                table: "movimiento_vacaciones",
                columns: new[] { "periodo_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_movimiento_vacaciones_solicitud_id_institucion_id",
                table: "movimiento_vacaciones",
                columns: new[] { "solicitud_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_periodo_vacaciones_institucion_id",
                table: "periodo_vacaciones",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_periodo_vacaciones_persona_id_anio_ordinal",
                table: "periodo_vacaciones",
                columns: new[] { "persona_id", "anio_ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_periodo_vacaciones_persona_id_institucion_id",
                table: "periodo_vacaciones",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_proceso_colectivo_vacaciones_institucion_id",
                table: "proceso_colectivo_vacaciones",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_tramo_proceso_colectivo_institucion_id",
                table: "tramo_proceso_colectivo",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_tramo_proceso_colectivo_proceso_id_institucion_id",
                table: "tramo_proceso_colectivo",
                columns: new[] { "proceso_id", "institucion_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_solicitud_vacaciones_proceso_colectivo_vacaciones_proceso_c~",
                table: "solicitud_vacaciones",
                columns: new[] { "proceso_colectivo_id", "institucion_id" },
                principalTable: "proceso_colectivo_vacaciones",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_solicitud_vacaciones_solicitud_vacaciones_boleta_madre_id_i~",
                table: "solicitud_vacaciones",
                columns: new[] { "boleta_madre_id", "institucion_id" },
                principalTable: "solicitud_vacaciones",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "periodo_vacaciones", "dia_vacaciones", "movimiento_vacaciones", "proceso_colectivo_vacaciones", "tramo_proceso_colectivo" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('vacaciones','colectiva.generar'),('vacaciones','colectiva.aprobar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'vacaciones' AND accion IN ('colectiva.generar','colectiva.aprobar'));");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'vacaciones' AND accion IN ('colectiva.generar','colectiva.aprobar');");
            migrationBuilder.DropForeignKey(
                name: "FK_solicitud_vacaciones_proceso_colectivo_vacaciones_proceso_c~",
                table: "solicitud_vacaciones");

            migrationBuilder.DropForeignKey(
                name: "FK_solicitud_vacaciones_solicitud_vacaciones_boleta_madre_id_i~",
                table: "solicitud_vacaciones");

            migrationBuilder.DropTable(
                name: "dia_vacaciones");

            migrationBuilder.DropTable(
                name: "movimiento_vacaciones");

            migrationBuilder.DropTable(
                name: "tramo_proceso_colectivo");

            migrationBuilder.DropTable(
                name: "periodo_vacaciones");

            migrationBuilder.DropTable(
                name: "proceso_colectivo_vacaciones");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_solicitud_vacaciones_id_institucion_id",
                table: "solicitud_vacaciones");

            migrationBuilder.DropIndex(
                name: "IX_solicitud_vacaciones_boleta_madre_id_institucion_id",
                table: "solicitud_vacaciones");

            migrationBuilder.DropIndex(
                name: "IX_solicitud_vacaciones_proceso_colectivo_id_institucion_id",
                table: "solicitud_vacaciones");

            migrationBuilder.DropColumn(
                name: "boleta_madre_id",
                table: "solicitud_vacaciones");

            migrationBuilder.DropColumn(
                name: "proceso_colectivo_id",
                table: "solicitud_vacaciones");

            migrationBuilder.DropColumn(
                name: "tipo",
                table: "solicitud_vacaciones");

            migrationBuilder.AlterColumn<int>(
                name: "dias_habiles",
                table: "solicitud_vacaciones",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(5,1)",
                oldPrecision: 5,
                oldScale: 1);
        }
    }
}
