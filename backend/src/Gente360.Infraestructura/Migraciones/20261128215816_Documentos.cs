using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Documentos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_tipo_documental_id_institucion_id",
                table: "tipo_documental",
                columns: new[] { "id", "institucion_id" });

            migrationBuilder.CreateTable(
                name: "documento",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_documental_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    huella_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    referencia_objeto = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    tamano_bytes = table.Column<long>(type: "bigint", nullable: false),
                    confidencialidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    creado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_documento", x => x.id);
                    table.CheckConstraint("ck_documento_confidencialidad", "confidencialidad IN ('normal', 'confidencial', 'reservado')");
                    table.CheckConstraint("ck_documento_huella", "length(huella_sha256) = 64");
                    table.CheckConstraint("ck_documento_tamano", "tamano_bytes >= 0");
                    table.ForeignKey(
                        name: "FK_documento_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_documento_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_documento_tipo_documental_tipo_documental_id_institucion_id",
                        columns: x => new { x.tipo_documental_id, x.institucion_id },
                        principalTable: "tipo_documental",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_documento_institucion_id_persona_id",
                table: "documento",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_documento_persona_id_institucion_id",
                table: "documento",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_documento_tipo_documental_id_institucion_id",
                table: "documento",
                columns: new[] { "tipo_documental_id", "institucion_id" });

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            migrationBuilder.Sql("ALTER TABLE documento ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY aislamiento_institucion ON documento
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON documento TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "documento");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_tipo_documental_id_institucion_id",
                table: "tipo_documental");
        }
    }
}
