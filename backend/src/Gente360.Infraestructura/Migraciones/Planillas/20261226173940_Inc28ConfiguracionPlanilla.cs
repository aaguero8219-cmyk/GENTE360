using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc28ConfiguracionPlanilla : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "configuracion_planilla",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_institucion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    aguinaldo_mes_inicio = table.Column<int>(type: "integer", nullable: true),
                    aguinaldo_validado = table.Column<bool>(type: "boolean", nullable: false),
                    frecuencia_pago = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    redondeo_decimales = table.Column<int>(type: "integer", nullable: true),
                    actualizado_por = table.Column<long>(type: "bigint", nullable: false),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_configuracion_planilla", x => x.id);
                    table.UniqueConstraint("AK_configuracion_planilla_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "parametro_institucion",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_parametro_institucion", x => x.id);
                    table.UniqueConstraint("AK_parametro_institucion_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateIndex(
                name: "ux_configuracion_planilla_institucion",
                schema: "planilla",
                table: "configuracion_planilla",
                column: "institucion_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_parametro_institucion_codigo_desde_vivo",
                schema: "planilla",
                table: "parametro_institucion",
                columns: new[] { "institucion_id", "codigo", "vigente_desde" },
                unique: true,
                filter: "estado <> 'Rechazado'");

            // Excepciones institucionales: las MISMAS reglas de BD que parametro_nacional (Inc28ParametroNacional), con la
            // institucion como primer termino de la exclusion. Triggers reutilizados (ambos genericos sobre la fila):
            // proteger_aprobado (aprobado inmutable salvo cerrar vigencia; no se debilita) y proteger_parametro_rechazado
            // (rechazado definitivo). Sin datos sembrados.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.parametro_institucion
  ADD CONSTRAINT fk_parametro_institucion_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT ck_parametro_institucion_estado CHECK (estado IN ('Propuesto', 'Aprobado', 'Rechazado')),
  ADD CONSTRAINT ck_parametro_institucion_tipo CHECK (tipo IN ('Tasa', 'Monto', 'Tramos')),
  ADD CONSTRAINT ck_parametro_institucion_vigencia CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde),
  ADD CONSTRAINT ck_parametro_institucion_norma CHECK (btrim(norma) <> ''),
  ADD CONSTRAINT ck_parametro_institucion_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por),
  ADD CONSTRAINT ck_parametro_institucion_resolucion
    CHECK (estado = 'Propuesto' OR (resuelto_por IS NOT NULL AND resuelto_en IS NOT NULL)),
  ADD CONSTRAINT ex_parametro_institucion_sin_solape EXCLUDE USING gist (
    institucion_id WITH =, codigo WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado');
CREATE TRIGGER tr_parametro_institucion_aprobado BEFORE UPDATE ON planilla.parametro_institucion
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_aprobado();
CREATE TRIGGER tr_parametro_institucion_rechazado BEFORE UPDATE ON planilla.parametro_institucion
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_parametro_rechazado();");

            // Configuracion: una por institucion (indice unico de arriba); dominios de valores tambien en la BD.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.configuracion_planilla
  ADD CONSTRAINT fk_configuracion_planilla_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT ck_configuracion_planilla_tipo
    CHECK (tipo_institucion IS NULL OR tipo_institucion IN ('GobiernoCentral', 'Autonoma', 'Semiautonoma', 'Municipalidad')),
  ADD CONSTRAINT ck_configuracion_planilla_frecuencia
    CHECK (frecuencia_pago IS NULL OR frecuencia_pago IN ('Semanal', 'Bisemanal', 'Quincenal', 'Mensual')),
  ADD CONSTRAINT ck_configuracion_planilla_aguinaldo
    CHECK (aguinaldo_mes_inicio IS NULL OR aguinaldo_mes_inicio BETWEEN 1 AND 12),
  ADD CONSTRAINT ck_configuracion_planilla_aguinaldo_validado
    CHECK (NOT aguinaldo_validado OR aguinaldo_mes_inicio IS NOT NULL),
  ADD CONSTRAINT ck_configuracion_planilla_redondeo
    CHECK (redondeo_decimales IS NULL OR redondeo_decimales BETWEEN 0 AND 2);");

            // Aislamiento por institucion y DML sin DELETE para el rol de la app.
            foreach (var tabla in new[] { "planilla.parametro_institucion", "planilla.configuracion_planilla" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE ON {tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "configuracion_planilla",
                schema: "planilla");

            migrationBuilder.DropTable(
                name: "parametro_institucion",
                schema: "planilla");
        }
    }
}
