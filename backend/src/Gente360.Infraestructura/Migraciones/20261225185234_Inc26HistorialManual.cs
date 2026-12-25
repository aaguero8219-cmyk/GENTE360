using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc26HistorialManual : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "historial_manual_puesto",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    clase_puesto_id = table.Column<long>(type: "bigint", nullable: false),
                    numero = table.Column<int>(type: "integer", nullable: false),
                    descripcion_puesto_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    accion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_historial_manual_puesto", x => x.id);
                    table.UniqueConstraint("AK_historial_manual_puesto_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_historial_manual_puesto_clase_puesto_clase_puesto_id_instit~",
                        columns: x => new { x.clase_puesto_id, x.institucion_id },
                        principalTable: "clase_puesto",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_historial_manual_puesto_descripcion_puesto_descripcion_pues~",
                        columns: x => new { x.descripcion_puesto_id, x.institucion_id },
                        principalTable: "descripcion_puesto",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_historial_manual_puesto_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "cambio_historial_manual_puesto",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    historial_id = table.Column<long>(type: "bigint", nullable: false),
                    campo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    valor_anterior = table.Column<string>(type: "text", nullable: true),
                    valor_nuevo = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cambio_historial_manual_puesto", x => x.id);
                    table.ForeignKey(
                        name: "FK_cambio_historial_manual_puesto_historial_manual_puesto_hist~",
                        columns: x => new { x.historial_id, x.institucion_id },
                        principalTable: "historial_manual_puesto",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_cambio_historial_manual_puesto_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_cambio_historial_manual_puesto_historial_id",
                table: "cambio_historial_manual_puesto",
                column: "historial_id");

            migrationBuilder.CreateIndex(
                name: "IX_cambio_historial_manual_puesto_historial_id_institucion_id",
                table: "cambio_historial_manual_puesto",
                columns: new[] { "historial_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_cambio_historial_manual_puesto_institucion_id",
                table: "cambio_historial_manual_puesto",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_historial_manual_puesto_clase_puesto_id_institucion_id",
                table: "historial_manual_puesto",
                columns: new[] { "clase_puesto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_historial_manual_puesto_descripcion_puesto_id_institucion_id",
                table: "historial_manual_puesto",
                columns: new[] { "descripcion_puesto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_historial_manual_puesto_numero",
                table: "historial_manual_puesto",
                columns: new[] { "institucion_id", "clase_puesto_id", "numero" },
                unique: true);

            // --- RLS por institucion y DML del rol de la app. El historial es INMUTABLE (RQ 08-08): solo SELECT e INSERT, sin UPDATE ni DELETE. ---
            foreach (var tabla in new[] { "historial_manual_puesto", "cambio_historial_manual_puesto" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT ON {tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cambio_historial_manual_puesto");

            migrationBuilder.DropTable(
                name: "historial_manual_puesto");
        }
    }
}
