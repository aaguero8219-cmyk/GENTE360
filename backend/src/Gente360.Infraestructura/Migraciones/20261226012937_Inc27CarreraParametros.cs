using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27CarreraParametros : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "parametros_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    regimen = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    modo_activacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tipo_aprobacion_id = table.Column<long>(type: "bigint", nullable: true),
                    dias_aviso = table.Column<int[]>(type: "integer[]", nullable: false),
                    fecha_corte_ley_9635 = table.Column<DateOnly>(type: "date", nullable: false),
                    meses_validez_salario_referencia = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parametros_carrera", x => x.id);
                    table.UniqueConstraint("AK_parametros_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_parametros_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_parametros_carrera_institucion",
                table: "parametros_carrera",
                column: "institucion_id",
                unique: true);

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            migrationBuilder.Sql("ALTER TABLE parametros_carrera ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON parametros_carrera USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON parametros_carrera TO gente360_app;");

            // --- Permisos del modulo (idempotente). ---
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('carrera','ver'),('carrera','gestionar'),('carrera','resolver'),('carrera','configurar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'carrera');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'carrera';");
            migrationBuilder.DropTable(
                name: "parametros_carrera");
        }
    }
}
