using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc21Delegacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "delegacion_aprobacion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_delegante_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_suplente_id = table.Column<long>(type: "bigint", nullable: false),
                    alcance = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tipo_tramite = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    vigencia_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigencia_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    motivo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    limite_monto = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    observacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    registrado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delegacion_aprobacion", x => x.id);
                    table.UniqueConstraint("AK_delegacion_aprobacion_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.CheckConstraint("ck_delegacion_rango", "vigencia_hasta IS NULL OR vigencia_hasta > vigencia_desde");
                    table.ForeignKey(
                        name: "FK_delegacion_aprobacion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_delegacion_aprobacion_persona_persona_delegante_id_instituc~",
                        columns: x => new { x.persona_delegante_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_delegacion_aprobacion_persona_persona_suplente_id_instituci~",
                        columns: x => new { x.persona_suplente_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_delegacion_aprobacion_institucion_id_persona_delegante_id_v~",
                table: "delegacion_aprobacion",
                columns: new[] { "institucion_id", "persona_delegante_id", "vigencia_desde" });

            migrationBuilder.CreateIndex(
                name: "IX_delegacion_aprobacion_institucion_id_persona_suplente_id",
                table: "delegacion_aprobacion",
                columns: new[] { "institucion_id", "persona_suplente_id" });

            migrationBuilder.CreateIndex(
                name: "IX_delegacion_aprobacion_persona_delegante_id_institucion_id",
                table: "delegacion_aprobacion",
                columns: new[] { "persona_delegante_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_delegacion_aprobacion_persona_suplente_id_institucion_id",
                table: "delegacion_aprobacion",
                columns: new[] { "persona_suplente_id", "institucion_id" });

            // --- RLS por institucion y DML para el rol de la app. ---
            foreach (var tabla in new[] { "delegacion_aprobacion" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "delegacion_aprobacion");
        }
    }
}
