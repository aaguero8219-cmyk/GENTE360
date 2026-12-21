using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc21TipoUnidad : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "nivel_jerarquico",
                table: "unidad",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "tipo_unidad_id",
                table: "unidad",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "tipo_unidad",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    nivel_default = table.Column<int>(type: "integer", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_unidad", x => x.id);
                    table.UniqueConstraint("AK_tipo_unidad_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_tipo_unidad_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_unidad_tipo_unidad_id_institucion_id",
                table: "unidad",
                columns: new[] { "tipo_unidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tipo_unidad_institucion_id_codigo",
                table: "tipo_unidad",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_unidad_tipo_unidad_tipo_unidad_id_institucion_id",
                table: "unidad",
                columns: new[] { "tipo_unidad_id", "institucion_id" },
                principalTable: "tipo_unidad",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            // --- RLS por institucion y DML para el rol de la app. ---
            foreach (var tabla in new[] { "tipo_unidad" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            // --- Permisos del recurso organigrama. ---
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('organigrama','ver'),('organigrama','gestionar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'organigrama');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'organigrama';");

            migrationBuilder.DropForeignKey(
                name: "FK_unidad_tipo_unidad_tipo_unidad_id_institucion_id",
                table: "unidad");

            migrationBuilder.DropTable(
                name: "tipo_unidad");

            migrationBuilder.DropIndex(
                name: "IX_unidad_tipo_unidad_id_institucion_id",
                table: "unidad");

            migrationBuilder.DropColumn(
                name: "nivel_jerarquico",
                table: "unidad");

            migrationBuilder.DropColumn(
                name: "tipo_unidad_id",
                table: "unidad");
        }
    }
}
