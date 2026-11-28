using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Catalogos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "clase_puesto",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clase_puesto", x => x.id);
                    table.ForeignKey(
                        name: "FK_clase_puesto_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "institucion_educativa",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    pais_codigo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_institucion_educativa", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "nivel_academico",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nivel_academico", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pais",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    codigo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pais", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tipo_documental",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_documental", x => x.id);
                    table.ForeignKey(
                        name: "FK_tipo_documental_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "unidad",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    padre_id = table.Column<long>(type: "bigint", nullable: true),
                    jefatura_persona_id = table.Column<long>(type: "bigint", nullable: true),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unidad", x => x.id);
                    table.UniqueConstraint("AK_unidad_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_unidad_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_unidad_unidad_padre_id_institucion_id",
                        columns: x => new { x.padre_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_clase_puesto_institucion_id_codigo",
                table: "clase_puesto",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_institucion_educativa_nombre",
                table: "institucion_educativa",
                column: "nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_nivel_academico_nombre",
                table: "nivel_academico",
                column: "nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pais_codigo",
                table: "pais",
                column: "codigo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tipo_documental_institucion_id_codigo",
                table: "tipo_documental",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_unidad_institucion_id_codigo",
                table: "unidad",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_unidad_padre_id_institucion_id",
                table: "unidad",
                columns: new[] { "padre_id", "institucion_id" });

            // --- RLS por institucion en los catalogos por institucion (mismo patron que el kernel). ---
            foreach (var tabla in new[] { "unidad", "clase_puesto", "tipo_documental" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"
CREATE POLICY aislamiento_institucion ON {tabla}
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            }
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON unidad, clase_puesto, tipo_documental TO gente360_app;");

            // --- Catalogos GLOBALES: la app solo lee; se siembran aqui (corre como admin). ---
            migrationBuilder.Sql("GRANT SELECT ON pais, nivel_academico, institucion_educativa TO gente360_app;");
            migrationBuilder.Sql("INSERT INTO pais (codigo, nombre) VALUES " +
                "('CR','Costa Rica'),('PA','Panam\u00e1'),('NI','Nicaragua'),('SV','El Salvador'),('GT','Guatemala')," +
                "('HN','Honduras'),('MX','M\u00e9xico'),('CO','Colombia'),('ES','Espa\u00f1a'),('US','Estados Unidos') " +
                "ON CONFLICT (codigo) DO NOTHING;");
            migrationBuilder.Sql("INSERT INTO nivel_academico (nombre, orden) VALUES " +
                "('Primaria',1),('Secundaria',2),('T\u00e9cnico',3),('Diplomado',4),('Bachillerato universitario',5)," +
                "('Licenciatura',6),('Maestr\u00eda',7),('Doctorado',8) " +
                "ON CONFLICT (nombre) DO NOTHING;");
            migrationBuilder.Sql("INSERT INTO institucion_educativa (nombre, pais_codigo) VALUES " +
                "('Universidad de Costa Rica','CR'),('Instituto Tecnol\u00f3gico de Costa Rica','CR')," +
                "('Universidad Nacional','CR'),('Universidad Estatal a Distancia','CR')," +
                "('Universidad T\u00e9cnica Nacional','CR'),('Instituto Nacional de Aprendizaje','CR') " +
                "ON CONFLICT (nombre) DO NOTHING;");

            // Permiso de edicion de catalogos (no estaba en el catalogo sembrado del kernel).
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('catalogos','editar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'catalogos' AND accion = 'editar');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'catalogos' AND accion = 'editar';");
            migrationBuilder.DropTable(
                name: "clase_puesto");

            migrationBuilder.DropTable(
                name: "institucion_educativa");

            migrationBuilder.DropTable(
                name: "nivel_academico");

            migrationBuilder.DropTable(
                name: "pais");

            migrationBuilder.DropTable(
                name: "tipo_documental");

            migrationBuilder.DropTable(
                name: "unidad");
        }
    }
}
