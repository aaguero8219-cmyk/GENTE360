using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class ConstanciaOficial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "solicitud_constancia_oficial",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    solicitada_por = table.Column<long>(type: "bigint", nullable: false),
                    emitida_por = table.Column<long>(type: "bigint", nullable: true),
                    solicitud_firma_id = table.Column<long>(type: "bigint", nullable: true),
                    documento_firmado_id = table.Column<long>(type: "bigint", nullable: true),
                    fecha_solicitud = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    fecha_firma = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_rechazo = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_constancia_oficial", x => x.id);
                    table.UniqueConstraint("AK_solicitud_constancia_oficial_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_solicitud_constancia_oficial_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_constancia_oficial_persona_persona_id_institucion~",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_constancia_oficial_institucion_id_persona_id",
                table: "solicitud_constancia_oficial",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_constancia_oficial_persona_id_institucion_id",
                table: "solicitud_constancia_oficial",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_constancia_oficial_pendiente",
                table: "solicitud_constancia_oficial",
                columns: new[] { "institucion_id", "persona_id", "tipo" },
                unique: true,
                filter: "estado = 'Solicitada'");

            // --- solicitud_constancia_oficial: tabla del tenant con RLS por institucion (patron del kernel).
            //     UPDATE se concede para las transiciones (en firma / firmada / rechazada). ---
            migrationBuilder.Sql("ALTER TABLE solicitud_constancia_oficial ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON solicitud_constancia_oficial USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON solicitud_constancia_oficial TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "solicitud_constancia_oficial");
        }
    }
}
