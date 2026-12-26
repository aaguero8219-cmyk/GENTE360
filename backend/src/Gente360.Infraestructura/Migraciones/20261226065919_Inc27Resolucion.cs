using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27Resolucion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // --- Guarda de BD del saldo (T4-m2): se normalizan filas previas (duplicados por persona+modalidad se suman en la de menor id; negativos a 0) antes de imponer unico + no negativo. ---
            migrationBuilder.Sql("UPDATE saldo_horas_carrera SET horas_recibidas = GREATEST(horas_recibidas,0), horas_usadas = GREATEST(horas_usadas,0), horas_disponibles = GREATEST(horas_disponibles,0), horas_perdidas = GREATEST(horas_perdidas,0);");
            migrationBuilder.Sql(@"UPDATE saldo_horas_carrera s SET horas_recibidas = t.r, horas_usadas = t.u, horas_disponibles = t.d, horas_perdidas = t.p
FROM (SELECT min(id) AS id, sum(horas_recibidas) AS r, sum(horas_usadas) AS u, sum(horas_disponibles) AS d, sum(horas_perdidas) AS p
      FROM saldo_horas_carrera GROUP BY institucion_id, persona_id, modalidad HAVING count(*) > 1) t WHERE s.id = t.id;");
            migrationBuilder.Sql(@"DELETE FROM saldo_horas_carrera s USING (SELECT id, row_number() OVER (PARTITION BY institucion_id, persona_id, modalidad ORDER BY id) AS rn FROM saldo_horas_carrera) d
WHERE s.id = d.id AND d.rn > 1;");

            migrationBuilder.AddColumn<string>(
                name: "metodo_resolucion",
                table: "solicitud_carrera",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "motivo_denegacion",
                table: "solicitud_carrera",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "plazo_recurso",
                table: "solicitud_carrera",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "requisito_capacitaciones",
                table: "solicitud_carrera",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "requisito_fuente",
                table: "solicitud_carrera",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "requisito_grado",
                table: "solicitud_carrera",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "resolucion_carrera_linea",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    atestado_tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    atestado_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    puntos = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    regla_aplicada_id = table.Column<long>(type: "bigint", nullable: false),
                    norma = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    rige = table.Column<DateOnly>(type: "date", nullable: false),
                    ultimo_dia_pago = table.Column<DateOnly>(type: "date", nullable: false),
                    valor_punto = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    proporcion = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    modalidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    horas_curso = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    horas_usadas = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    horas_sobrantes = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resolucion_carrera_linea", x => x.id);
                    table.UniqueConstraint("AK_resolucion_carrera_linea_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_resolucion_carrera_linea_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_resolucion_carrera_linea_regla_carrera_regla_aplicada_id_in~",
                        columns: x => new { x.regla_aplicada_id, x.institucion_id },
                        principalTable: "regla_carrera",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_resolucion_carrera_linea_solicitud_carrera_solicitud_id_ins~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_carrera",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "solicitud_carrera_juicio",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    atestado_tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    atestado_id = table.Column<long>(type: "bigint", nullable: false),
                    afin = table.Column<bool>(type: "boolean", nullable: true),
                    fundamento = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_carrera_juicio", x => x.id);
                    table.UniqueConstraint("AK_solicitud_carrera_juicio_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_solicitud_carrera_juicio_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_carrera_juicio_solicitud_carrera_solicitud_id_ins~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_carrera",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_saldo_horas_carrera_persona_modalidad",
                table: "saldo_horas_carrera",
                columns: new[] { "institucion_id", "persona_id", "modalidad" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_saldo_horas_carrera_no_negativo",
                table: "saldo_horas_carrera",
                sql: "horas_recibidas >= 0 AND horas_usadas >= 0 AND horas_disponibles >= 0 AND horas_perdidas >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_resolucion_carrera_linea_institucion_id",
                table: "resolucion_carrera_linea",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_resolucion_carrera_linea_regla_aplicada_id_institucion_id",
                table: "resolucion_carrera_linea",
                columns: new[] { "regla_aplicada_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_resolucion_carrera_linea_solicitud_id_institucion_id",
                table: "resolucion_carrera_linea",
                columns: new[] { "solicitud_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_resolucion_carrera_linea",
                table: "resolucion_carrera_linea",
                columns: new[] { "solicitud_id", "atestado_tipo", "atestado_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_carrera_juicio_institucion_id",
                table: "solicitud_carrera_juicio",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_carrera_juicio_solicitud_id_institucion_id",
                table: "solicitud_carrera_juicio",
                columns: new[] { "solicitud_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_solicitud_carrera_juicio",
                table: "solicitud_carrera_juicio",
                columns: new[] { "solicitud_id", "atestado_tipo", "atestado_id" },
                unique: true);

            // --- RLS por institucion y DML para el rol de la app en las tablas nuevas. Juicios: se reemplazan al volver a juzgar (sin DELETE). Lineas del plan: se reemplazan al reaprobar (con DELETE). ---
            foreach (var tabla in new[] { "solicitud_carrera_juicio", "resolucion_carrera_linea" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            }
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON solicitud_carrera_juicio TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, DELETE ON resolucion_carrera_linea TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "resolucion_carrera_linea");

            migrationBuilder.DropTable(
                name: "solicitud_carrera_juicio");

            migrationBuilder.DropIndex(
                name: "ux_saldo_horas_carrera_persona_modalidad",
                table: "saldo_horas_carrera");

            migrationBuilder.DropCheckConstraint(
                name: "ck_saldo_horas_carrera_no_negativo",
                table: "saldo_horas_carrera");

            migrationBuilder.DropColumn(
                name: "metodo_resolucion",
                table: "solicitud_carrera");

            migrationBuilder.DropColumn(
                name: "motivo_denegacion",
                table: "solicitud_carrera");

            migrationBuilder.DropColumn(
                name: "plazo_recurso",
                table: "solicitud_carrera");

            migrationBuilder.DropColumn(
                name: "requisito_capacitaciones",
                table: "solicitud_carrera");

            migrationBuilder.DropColumn(
                name: "requisito_fuente",
                table: "solicitud_carrera");

            migrationBuilder.DropColumn(
                name: "requisito_grado",
                table: "solicitud_carrera");
        }
    }
}
