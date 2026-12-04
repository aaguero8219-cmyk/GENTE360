using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Firma : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "solicitud_firma",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    referencia_externa = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    codigo_rubrica = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    firmantes_json = table.Column<string>(type: "jsonb", nullable: false),
                    entidad_tipo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    entidad_id = table.Column<long>(type: "bigint", nullable: false),
                    documento_firmado_id = table.Column<long>(type: "bigint", nullable: true),
                    evento_id = table.Column<Guid>(type: "uuid", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    fecha_cierre = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_firma", x => x.id);
                    table.UniqueConstraint("AK_solicitud_firma_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_solicitud_firma_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_firma_institucion_id_entidad_tipo_entidad_id",
                table: "solicitud_firma",
                columns: new[] { "institucion_id", "entidad_tipo", "entidad_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_firma_institucion_id_referencia_externa",
                table: "solicitud_firma",
                columns: new[] { "institucion_id", "referencia_externa" },
                unique: true);

            // --- solicitud_firma: tabla del tenant con RLS por institucion (patron del kernel).
            //     UPDATE se concede para cerrar la solicitud (firmada/no completada/cancelada). ---
            migrationBuilder.Sql("ALTER TABLE solicitud_firma ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON solicitud_firma USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON solicitud_firma TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "solicitud_firma");
        }
    }
}
