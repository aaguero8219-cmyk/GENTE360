using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc28EsquemaPlanilla : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Requiere que Gente360DbContext ya este migrado: crea el rol gente360_app (ver docs/despliegue-inc28.md).
            migrationBuilder.Sql(@"
CREATE EXTENSION IF NOT EXISTS btree_gist;
CREATE SCHEMA IF NOT EXISTS planilla;
GRANT USAGE ON SCHEMA planilla TO gente360_app;");

            // Los registros aprobados son inmutables: solo se permite cerrar su vigencia (vigente_hasta NULL -> fecha).
            migrationBuilder.Sql(@"
CREATE FUNCTION planilla.proteger_aprobado() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.estado <> 'Aprobado' THEN RETURN NEW; END IF;
    IF OLD.vigente_hasta IS NULL AND NEW.vigente_hasta IS NOT NULL
       AND (to_jsonb(NEW) - 'vigente_hasta') = (to_jsonb(OLD) - 'vigente_hasta') THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'registro aprobado: solo se puede cerrar su vigencia' USING ERRCODE = 'check_violation';
END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No se elimina el esquema: alli vive el historial de migraciones de este contexto.
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_aprobado();");
        }
    }
}
