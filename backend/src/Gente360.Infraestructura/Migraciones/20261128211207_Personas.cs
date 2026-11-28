using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Personas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "persona",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_identificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    numero_identificacion = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    primer_apellido = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    segundo_apellido = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    fecha_nacimiento = table.Column<DateOnly>(type: "date", nullable: true),
                    correo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    telefono = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    direccion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    unidad_id = table.Column<long>(type: "bigint", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_ingreso = table.Column<DateOnly>(type: "date", nullable: false),
                    fecha_base_antiguedad = table.Column<DateOnly>(type: "date", nullable: false),
                    contactos_emergencia = table.Column<string>(type: "jsonb", nullable: false),
                    beneficiarios = table.Column<string>(type: "jsonb", nullable: false),
                    campos_adicionales = table.Column<string>(type: "jsonb", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_persona", x => x.id);
                    table.UniqueConstraint("AK_persona_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_persona_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_persona_unidad_unidad_id_institucion_id",
                        columns: x => new { x.unidad_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_unidad_jefatura_persona_id_institucion_id",
                table: "unidad",
                columns: new[] { "jefatura_persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_persona_institucion_id_estado",
                table: "persona",
                columns: new[] { "institucion_id", "estado" });

            migrationBuilder.CreateIndex(
                name: "IX_persona_institucion_id_tipo_identificacion_numero_identific~",
                table: "persona",
                columns: new[] { "institucion_id", "tipo_identificacion", "numero_identificacion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_persona_unidad_id_institucion_id",
                table: "persona",
                columns: new[] { "unidad_id", "institucion_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_unidad_persona_jefatura_persona_id_institucion_id",
                table: "unidad",
                columns: new[] { "jefatura_persona_id", "institucion_id" },
                principalTable: "persona",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            migrationBuilder.Sql("ALTER TABLE persona ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY aislamiento_institucion ON persona
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON persona TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_unidad_persona_jefatura_persona_id_institucion_id",
                table: "unidad");

            migrationBuilder.DropTable(
                name: "persona");

            migrationBuilder.DropIndex(
                name: "IX_unidad_jefatura_persona_id_institucion_id",
                table: "unidad");
        }
    }
}
