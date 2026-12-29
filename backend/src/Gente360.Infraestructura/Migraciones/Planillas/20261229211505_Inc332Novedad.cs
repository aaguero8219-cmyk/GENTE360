using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc332Novedad : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "novedad_planilla",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    origen_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_rige = table.Column<DateOnly>(type: "date", nullable: false),
                    detalle = table.Column<string>(type: "jsonb", nullable: false),
                    concepto_id = table.Column<long>(type: "bigint", nullable: true),
                    monto = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    cantidad = table.Column<decimal>(type: "numeric(9,2)", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    mensaje = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    registrado_por = table.Column<long>(type: "bigint", nullable: true),
                    registrado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    anulada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    anulada_por = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_novedad_planilla", x => x.id);
                    table.UniqueConstraint("AK_novedad_planilla_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_novedad_planilla_concepto",
                schema: "planilla",
                table: "novedad_planilla",
                columns: new[] { "concepto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ix_novedad_planilla_persona_fecha",
                schema: "planilla",
                table: "novedad_planilla",
                columns: new[] { "institucion_id", "persona_id", "fecha_rige" });

            migrationBuilder.CreateIndex(
                name: "ux_novedad_planilla_origen_version",
                schema: "planilla",
                table: "novedad_planilla",
                columns: new[] { "institucion_id", "origen", "origen_id", "version" },
                unique: true);

            // Reglas de BD (R6, R7, R13): FK compuestas a public.persona y a concepto con admite_plus (reusa uq_concepto_admite_plus del
            // Inc 31: una novedad manual solo paga un concepto de Pago y origen General, nunca el de carrera), CHECK de enums y de
            // coherencia por origen, dos personas, y el trigger proteger_novedad con las unicas transiciones admitidas y el de main impedir_resolver_propio (nadie resuelve lo propio).
            migrationBuilder.Sql(@"
ALTER TABLE planilla.novedad_planilla
  ADD COLUMN concepto_admite_plus boolean GENERATED ALWAYS AS (true) STORED;
ALTER TABLE planilla.novedad_planilla
  ADD CONSTRAINT fk_novedad_planilla_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_novedad_planilla_persona FOREIGN KEY (persona_id, institucion_id) REFERENCES public.persona (id, institucion_id),
  ADD CONSTRAINT fk_novedad_planilla_concepto FOREIGN KEY (concepto_id, institucion_id, concepto_admite_plus)
    REFERENCES planilla.concepto (id, institucion_id, admite_plus),
  ADD CONSTRAINT ck_novedad_planilla_origen CHECK (origen IN ('Nombramiento', 'Cese', 'Carrera', 'Manual')),
  ADD CONSTRAINT ck_novedad_planilla_tipo
    CHECK (tipo IN ('Ingreso', 'Movimiento', 'Cese', 'CarreraAlta', 'CarreraBaja', 'CarreraCambio', 'PagoManual')),
  ADD CONSTRAINT ck_novedad_planilla_estado
    CHECK (estado IN ('Recibida', 'Sustituida', 'Error', 'Propuesta', 'Aprobada', 'Rechazada', 'Anulada')),
  ADD CONSTRAINT ck_novedad_planilla_version CHECK (version >= 1),
  ADD CONSTRAINT ck_novedad_planilla_manual_concepto CHECK ((origen = 'Manual') = (concepto_id IS NOT NULL)),
  ADD CONSTRAINT ck_novedad_planilla_manual_importe CHECK (origen <> 'Manual' OR ((monto IS NULL) <> (cantidad IS NULL))),
  ADD CONSTRAINT ck_novedad_planilla_sincronizada_sin_importe CHECK (origen = 'Manual' OR (monto IS NULL AND cantidad IS NULL)),
  ADD CONSTRAINT ck_novedad_planilla_monto CHECK (monto IS NULL OR monto > 0),
  ADD CONSTRAINT ck_novedad_planilla_cantidad CHECK (cantidad IS NULL OR cantidad > 0),
  ADD CONSTRAINT ck_novedad_planilla_tipo_origen CHECK ((origen = 'Manual') = (tipo = 'PagoManual')),
  ADD CONSTRAINT ck_novedad_planilla_estado_origen
    CHECK ((origen = 'Manual') = (estado IN ('Propuesta', 'Aprobada', 'Rechazada', 'Anulada'))),
  ADD CONSTRAINT ck_novedad_planilla_manual_registrado CHECK (origen <> 'Manual' OR registrado_por IS NOT NULL),
  ADD CONSTRAINT ck_novedad_planilla_huella CHECK (origen = 'Manual' OR estado = 'Error' OR huella ~ '^[0-9a-f]{64}$'),
  ADD CONSTRAINT ck_novedad_planilla_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> registrado_por),
  ADD CONSTRAINT ck_novedad_planilla_resolucion
    CHECK (estado NOT IN ('Aprobada', 'Rechazada') OR (resuelto_por IS NOT NULL AND resuelto_en IS NOT NULL)),
  ADD CONSTRAINT ck_novedad_planilla_anulada CHECK ((estado = 'Anulada') = (anulada_en IS NOT NULL)),
  ADD CONSTRAINT fk_novedad_planilla_anulada_por FOREIGN KEY (anulada_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT ck_novedad_planilla_anulada_por CHECK ((anulada_en IS NULL) = (anulada_por IS NULL));

-- Unicas transiciones: Error -> Recibida|Error (cambian detalle, huella, mensaje y, si la fila origen cambio mientras fallaba,
-- tipo y fecha de rige), Recibida -> Sustituida, Propuesta -> Aprobada|Rechazada (con resuelto_*), Aprobada|Propuesta ->
-- Anulada (con anulada_en y anulada_por, las dos a la vez). La columna generada se excluye: en un BEFORE UPDATE aun no esta calculada en NEW.
CREATE FUNCTION planilla.proteger_novedad() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    antes jsonb := to_jsonb(OLD) - 'concepto_admite_plus';
    despues jsonb := to_jsonb(NEW) - 'concepto_admite_plus';
BEGIN
    IF despues = antes THEN RETURN NEW; END IF;
    IF OLD.estado = 'Error' AND NEW.estado IN ('Recibida', 'Error')
       AND (despues - ARRAY['estado', 'detalle', 'huella', 'mensaje', 'tipo', 'fecha_rige'])
         = (antes - ARRAY['estado', 'detalle', 'huella', 'mensaje', 'tipo', 'fecha_rige']) THEN
        RETURN NEW;
    END IF;
    IF OLD.estado = 'Recibida' AND NEW.estado = 'Sustituida' AND (despues - 'estado') = (antes - 'estado') THEN
        RETURN NEW;
    END IF;
    IF OLD.estado = 'Propuesta' AND NEW.estado IN ('Aprobada', 'Rechazada') AND OLD.resuelto_por IS NULL
       AND (despues - ARRAY['estado', 'resuelto_por', 'resuelto_en']) = (antes - ARRAY['estado', 'resuelto_por', 'resuelto_en']) THEN
        RETURN NEW;
    END IF;
    IF OLD.estado IN ('Aprobada', 'Propuesta') AND NEW.estado = 'Anulada' AND OLD.anulada_en IS NULL AND OLD.anulada_por IS NULL
       AND NEW.anulada_en IS NOT NULL AND NEW.anulada_por IS NOT NULL
       AND (despues - ARRAY['estado', 'anulada_en', 'anulada_por']) = (antes - ARRAY['estado', 'anulada_en', 'anulada_por']) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'novedad de planilla: cambio no permitido de % a %', OLD.estado, NEW.estado USING ERRCODE = 'check_violation';
END $$;
CREATE TRIGGER tr_novedad_planilla_proteger BEFORE UPDATE ON planilla.novedad_planilla
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_novedad();");

            migrationBuilder.Sql("CREATE TRIGGER tr_novedad_planilla_propio BEFORE INSERT OR UPDATE ON planilla.novedad_planilla FOR EACH ROW EXECUTE FUNCTION planilla.impedir_resolver_propio();");
            // Nadie anula una novedad sobre sus propios datos, tampoco escribiendo directo en la BD (mismo patron que
            // impedir_resolver_propio: SECURITY DEFINER para no depender de lo que la RLS deje ver en usuario).
            migrationBuilder.Sql(@"
CREATE FUNCTION planilla.impedir_anular_propio() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $fn$
BEGIN
    IF NEW.anulada_por IS NOT NULL AND EXISTS (
        SELECT 1 FROM public.usuario u WHERE u.id = NEW.anulada_por AND u.persona_id = NEW.persona_id) THEN
        RAISE EXCEPTION 'nadie anula una novedad sobre sus propios datos' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;
CREATE TRIGGER tr_novedad_planilla_anular_propio BEFORE INSERT OR UPDATE ON planilla.novedad_planilla
  FOR EACH ROW EXECUTE FUNCTION planilla.impedir_anular_propio();");
            migrationBuilder.Sql("ALTER TABLE planilla.novedad_planilla ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON planilla.novedad_planilla USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON planilla.novedad_planilla TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "novedad_planilla",
                schema: "planilla");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_novedad();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.impedir_anular_propio();");
        }
    }
}
