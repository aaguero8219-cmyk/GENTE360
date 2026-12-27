using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc28ParametroNacional : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "planilla");

            migrationBuilder.CreateTable(
                name: "parametro_nacional",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    valor = table.Column<string>(type: "jsonb", nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    norma = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    propuesto_por = table.Column<long>(type: "bigint", nullable: false),
                    propuesto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parametro_nacional", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_parametro_nacional_codigo_desde_vivo",
                schema: "planilla",
                table: "parametro_nacional",
                columns: new[] { "codigo", "vigente_desde" },
                unique: true,
                filter: "estado <> 'Rechazado'");

            // Reglas que protege la BD (no las modela EF). Sin datos: ningun parametro se siembra (menos aun aprobado).
            // estado/tipo NOT NULL (arriba): proteger_aprobado() compara OLD.estado <> 'Aprobado'.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.parametro_nacional
  ADD CONSTRAINT ck_parametro_nacional_estado CHECK (estado IN ('Propuesto', 'Aprobado', 'Rechazado')),
  ADD CONSTRAINT ck_parametro_nacional_tipo CHECK (tipo IN ('Tasa', 'Monto', 'Tramos')),
  ADD CONSTRAINT ck_parametro_nacional_vigencia CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde),
  ADD CONSTRAINT ck_parametro_nacional_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por),
  ADD CONSTRAINT ex_parametro_nacional_sin_solape EXCLUDE USING gist (
    codigo WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado');
CREATE TRIGGER tr_parametro_nacional_aprobado BEFORE UPDATE ON planilla.parametro_nacional
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_aprobado();");

            // Ciclo de aprobacion impuesto en la BD (no solo en la app): todo lo que no es Propuesto lleva quien y cuando
            // lo resolvio (con dos_personas, nadie aprueba ni rechaza lo suyo, tampoco por INSERT directo), y un Rechazado
            // es definitivo: no vuelve a Propuesto ni pasa a Aprobado ni cambia ningun dato. Funcion propia de esta tabla:
            // planilla.proteger_aprobado() (compartida con tablas futuras) no se toca.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.parametro_nacional
  ADD CONSTRAINT ck_parametro_nacional_resolucion
    CHECK (estado = 'Propuesto' OR (resuelto_por IS NOT NULL AND resuelto_en IS NOT NULL));
CREATE FUNCTION planilla.proteger_parametro_rechazado() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
    IF OLD.estado = 'Rechazado' AND to_jsonb(NEW) IS DISTINCT FROM to_jsonb(OLD) THEN
        RAISE EXCEPTION 'parametro rechazado: es definitivo y no se modifica' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;
CREATE TRIGGER tr_parametro_nacional_rechazado BEFORE UPDATE ON planilla.parametro_nacional
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_parametro_rechazado();");

            // Toda institucion lee; solo escribe una sesion SIN institucion (plataforma). Sin DELETE para nadie.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.parametro_nacional ENABLE ROW LEVEL SECURITY;
CREATE POLICY lectura_general ON planilla.parametro_nacional FOR SELECT USING (true);
CREATE POLICY alta_plataforma ON planilla.parametro_nacional FOR INSERT
  WITH CHECK (NULLIF(current_setting('app.institucion_id', true), '') IS NULL);
CREATE POLICY cambio_plataforma ON planilla.parametro_nacional FOR UPDATE
  USING (NULLIF(current_setting('app.institucion_id', true), '') IS NULL);
GRANT SELECT, INSERT, UPDATE ON planilla.parametro_nacional TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "parametro_nacional",
                schema: "planilla");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_parametro_rechazado();");
        }
    }
}
