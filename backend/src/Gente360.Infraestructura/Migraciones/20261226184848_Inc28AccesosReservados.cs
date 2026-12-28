using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc28AccesosReservados : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "acceso_reservado",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    recurso = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    accion = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    confirmado_por = table.Column<long>(type: "bigint", nullable: false),
                    confirmado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    motivo_suspension = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_acceso_reservado", x => x.id);
                    table.CheckConstraint("ck_acceso_reservado_estado", "estado IN ('Confirmado','Suspendido')");
                    table.CheckConstraint("ck_acceso_reservado_no_autoconfirmado", "confirmado_por <> usuario_id");
                    table.ForeignKey(
                        name: "FK_acceso_reservado_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_acceso_reservado_usuario_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "custodio_acceso",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    recurso = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    designado_por = table.Column<long>(type: "bigint", nullable: false),
                    designado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    retirado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_custodio_acceso", x => x.id);
                    table.ForeignKey(
                        name: "FK_custodio_acceso_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_custodio_acceso_usuario_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_acceso_reservado_institucion_id_usuario_id_recurso_accion",
                table: "acceso_reservado",
                columns: new[] { "institucion_id", "usuario_id", "recurso", "accion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_acceso_reservado_usuario_id",
                table: "acceso_reservado",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "IX_custodio_acceso_usuario_id",
                table: "custodio_acceso",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ux_custodio_acceso_vigente",
                table: "custodio_acceso",
                columns: new[] { "institucion_id", "usuario_id", "recurso" },
                unique: true,
                filter: "retirado_en IS NULL");

            // --- RLS por institucion y DML para el rol de la app. custodio_acceso sin DELETE: se retira (retirado_en), no se borra.
            foreach (var tabla in new[] { "acceso_reservado", "custodio_acceso" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            }
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON acceso_reservado TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON custodio_acceso TO gente360_app;");

            // --- Permisos del recurso reservado planilla (sin bypass de administracion: ver RecursosReservados). ---
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('planilla','ver'), ('planilla','calcular'), ('planilla','configurar'), ('planilla','revisar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'planilla');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'planilla';");

            migrationBuilder.DropTable(
                name: "acceso_reservado");

            migrationBuilder.DropTable(
                name: "custodio_acceso");
        }
    }
}
