using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27Solicitud : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "solicitud_carrera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_recibo = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    responsable_estudio_id = table.Column<long>(type: "bigint", nullable: true),
                    resolutor_id = table.Column<long>(type: "bigint", nullable: true),
                    firma_id = table.Column<long>(type: "bigint", nullable: true),
                    documento_resolucion_id = table.Column<long>(type: "bigint", nullable: true),
                    fecha_resolucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_carrera", x => x.id);
                    table.UniqueConstraint("AK_solicitud_carrera_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_solicitud_carrera_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_carrera_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_carrera_institucion_id_estado",
                table: "solicitud_carrera",
                columns: new[] { "institucion_id", "estado" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_carrera_institucion_id_persona_id",
                table: "solicitud_carrera",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_carrera_persona_id_institucion_id",
                table: "solicitud_carrera",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion y DML para el rol de la app. Agregado con estado: sin DELETE. ---
            migrationBuilder.Sql("ALTER TABLE solicitud_carrera ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON solicitud_carrera USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON solicitud_carrera TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "solicitud_carrera");
        }
    }
}
