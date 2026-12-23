using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc25Reclutamiento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evento_reclutamiento_recibido",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    evento_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    recibido = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evento_reclutamiento_recibido", x => x.id);
                    table.ForeignKey(
                        name: "FK_evento_reclutamiento_recibido_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "seleccion_reclutamiento",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    concurso = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    tipo_concurso = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    resultado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_cierre = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    plaza_codigo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    cargo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    id_candidato = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    persona_id = table.Column<long>(type: "bigint", nullable: true),
                    identificacion = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    nombre_candidato = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    estado_local = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    puntaje = table.Column<int>(type: "integer", nullable: true),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    recibido = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    procesado = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_seleccion_reclutamiento", x => x.id);
                    table.ForeignKey(
                        name: "FK_seleccion_reclutamiento_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_seleccion_reclutamiento_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_evento_reclutamiento_recibido_institucion_id_evento_id",
                table: "evento_reclutamiento_recibido",
                columns: new[] { "institucion_id", "evento_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_seleccion_reclutamiento_institucion_id_concurso",
                table: "seleccion_reclutamiento",
                columns: new[] { "institucion_id", "concurso" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_seleccion_reclutamiento_persona_id_institucion_id",
                table: "seleccion_reclutamiento",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion y DML para el rol de la app. ---
            foreach (var tabla in new[] { "seleccion_reclutamiento", "evento_reclutamiento_recibido" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            // --- Permiso del recurso reclutamiento. ---
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('reclutamiento','gestionar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'reclutamiento');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'reclutamiento';");

            migrationBuilder.DropTable(
                name: "evento_reclutamiento_recibido");

            migrationBuilder.DropTable(
                name: "seleccion_reclutamiento");
        }
    }
}
