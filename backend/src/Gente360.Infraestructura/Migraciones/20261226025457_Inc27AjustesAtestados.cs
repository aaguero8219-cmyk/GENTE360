using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27AjustesAtestados : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "jornada_id",
                table: "plaza",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "jornada_id",
                table: "nombramiento",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "proporcion",
                table: "jornada",
                type: "numeric(4,3)",
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddCheckConstraint(
                name: "ck_jornada_proporcion",
                table: "jornada",
                sql: "proporcion > 0 AND proporcion <= 1");

            migrationBuilder.AddColumn<string>(
                name: "origen_licenciatura",
                table: "grado_academico",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "financiamiento",
                table: "capacitacion",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "SinDeclarar");

            // Mapeo del bool historico: true -> InstitucionPublica, false -> SinDeclarar (el enum persiste como nombre).
            migrationBuilder.Sql("UPDATE capacitacion SET financiamiento = CASE WHEN financiamiento_institucional THEN 'InstitucionPublica' ELSE 'SinDeclarar' END;");
            migrationBuilder.DropColumn(
                name: "financiamiento_institucional",
                table: "capacitacion");

            // Nivel academico "Especialidad" entre Licenciatura y Maestria. GradoAcademico referencia el id, no el orden,
            // asi que re-numerar es seguro. Idempotente: solo corre si Especialidad aun no existe.
            migrationBuilder.Sql("DO $$ BEGIN " +
                "IF NOT EXISTS (SELECT 1 FROM nivel_academico WHERE nombre = 'Especialidad') THEN " +
                "UPDATE nivel_academico SET orden = orden + 1 WHERE orden >= (SELECT orden FROM nivel_academico WHERE nombre = 'Maestr\u00eda'); " +
                "INSERT INTO nivel_academico (nombre, orden) VALUES ('Especialidad', (SELECT orden - 1 FROM nivel_academico WHERE nombre = 'Maestr\u00eda')); " +
                "END IF; END $$;");

            migrationBuilder.CreateIndex(
                name: "IX_plaza_jornada_id_institucion_id",
                table: "plaza",
                columns: new[] { "jornada_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_nombramiento_jornada_id_institucion_id",
                table: "nombramiento",
                columns: new[] { "jornada_id", "institucion_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_nombramiento_jornada_jornada_id_institucion_id",
                table: "nombramiento",
                columns: new[] { "jornada_id", "institucion_id" },
                principalTable: "jornada",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_plaza_jornada_jornada_id_institucion_id",
                table: "plaza",
                columns: new[] { "jornada_id", "institucion_id" },
                principalTable: "jornada",
                principalColumns: new[] { "id", "institucion_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_nombramiento_jornada_jornada_id_institucion_id",
                table: "nombramiento");

            migrationBuilder.DropForeignKey(
                name: "FK_plaza_jornada_jornada_id_institucion_id",
                table: "plaza");

            migrationBuilder.DropIndex(
                name: "IX_plaza_jornada_id_institucion_id",
                table: "plaza");

            migrationBuilder.DropIndex(
                name: "IX_nombramiento_jornada_id_institucion_id",
                table: "nombramiento");

            migrationBuilder.DropColumn(
                name: "jornada_id",
                table: "plaza");

            migrationBuilder.DropColumn(
                name: "jornada_id",
                table: "nombramiento");

            migrationBuilder.DropCheckConstraint(
                name: "ck_jornada_proporcion",
                table: "jornada");

            migrationBuilder.DropColumn(
                name: "proporcion",
                table: "jornada");

            migrationBuilder.DropColumn(
                name: "origen_licenciatura",
                table: "grado_academico");

            migrationBuilder.AddColumn<bool>(
                name: "financiamiento_institucional",
                table: "capacitacion",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("UPDATE capacitacion SET financiamiento_institucional = (financiamiento = 'InstitucionPublica');");
            migrationBuilder.DropColumn(
                name: "financiamiento",
                table: "capacitacion");

            migrationBuilder.Sql(@"DELETE FROM nivel_academico WHERE nombre = 'Especialidad' AND NOT EXISTS (SELECT 1 FROM grado_academico g WHERE g.nivel_academico_id = nivel_academico.id);
            UPDATE nivel_academico SET orden = orden - 1 WHERE orden > (SELECT COALESCE(MAX(orden),0) FROM nivel_academico WHERE nombre = 'Licenciatura') AND NOT EXISTS (SELECT 1 FROM nivel_academico WHERE nombre = 'Especialidad');");
        }
    }
}
