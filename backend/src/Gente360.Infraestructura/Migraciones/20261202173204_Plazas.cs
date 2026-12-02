using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Plazas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "plaza_id",
                table: "nombramiento",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "plaza",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    numero = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    clase = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    jornada = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    unidad_id = table.Column<long>(type: "bigint", nullable: true),
                    condicion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    categoria_salarial = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    monto_base = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    partida = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_plaza", x => x.id);
                    table.UniqueConstraint("AK_plaza_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_plaza_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_plaza_unidad_unidad_id_institucion_id",
                        columns: x => new { x.unidad_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "movimiento_plaza",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    plaza_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    justificacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    unidad_id = table.Column<long>(type: "bigint", nullable: true),
                    clase = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    jornada = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    condicion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    categoria_salarial = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    monto_base = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    partida = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    registrado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movimiento_plaza", x => x.id);
                    table.UniqueConstraint("AK_movimiento_plaza_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_movimiento_plaza_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_movimiento_plaza_plaza_plaza_id_institucion_id",
                        columns: x => new { x.plaza_id, x.institucion_id },
                        principalTable: "plaza",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_nombramiento_plaza_id_institucion_id",
                table: "nombramiento",
                columns: new[] { "plaza_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_movimiento_plaza_institucion_id_fecha",
                table: "movimiento_plaza",
                columns: new[] { "institucion_id", "fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_movimiento_plaza_plaza_id_institucion_id",
                table: "movimiento_plaza",
                columns: new[] { "plaza_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_plaza_unidad_id_institucion_id",
                table: "plaza",
                columns: new[] { "unidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_plaza_institucion_numero",
                table: "plaza",
                columns: new[] { "institucion_id", "numero" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_nombramiento_plaza_plaza_id_institucion_id",
                table: "nombramiento",
                columns: new[] { "plaza_id", "institucion_id" },
                principalTable: "plaza",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            // --- Ocupacion exclusiva (decision 11): una plaza la ocupa a lo sumo un nombramiento
            // vigente a la vez. btree_gist permite la igualdad de bigint dentro del indice GiST junto
            // al rango; el WHERE parcial deja fuera los nombramientos sin plaza asignada. ---
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(@"
ALTER TABLE nombramiento ADD CONSTRAINT ex_nombramiento_plaza_ocupacion
    EXCLUDE USING gist (
        institucion_id WITH =,
        plaza_id WITH =,
        daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&)
    WHERE (plaza_id IS NOT NULL);");

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            // plaza: DML completo; movimiento_plaza: append-only (solo SELECT/INSERT, es una bitacora).
            foreach (var tabla in new[] { "plaza", "movimiento_plaza" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"
CREATE POLICY aislamiento_institucion ON {tabla}
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            }
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON plaza TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT ON movimiento_plaza TO gente360_app;");

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('plazas','ver') ON CONFLICT (recurso, accion) DO NOTHING;");
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('plazas','gestionar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'plazas' AND accion IN ('ver','gestionar'));");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'plazas' AND accion IN ('ver','gestionar');");

            migrationBuilder.Sql("ALTER TABLE nombramiento DROP CONSTRAINT IF EXISTS ex_nombramiento_plaza_ocupacion;");

            migrationBuilder.DropForeignKey(
                name: "FK_nombramiento_plaza_plaza_id_institucion_id",
                table: "nombramiento");

            migrationBuilder.DropTable(
                name: "movimiento_plaza");

            migrationBuilder.DropTable(
                name: "plaza");

            migrationBuilder.DropIndex(
                name: "IX_nombramiento_plaza_id_institucion_id",
                table: "nombramiento");

            migrationBuilder.DropColumn(
                name: "plaza_id",
                table: "nombramiento");
        }
    }
}
