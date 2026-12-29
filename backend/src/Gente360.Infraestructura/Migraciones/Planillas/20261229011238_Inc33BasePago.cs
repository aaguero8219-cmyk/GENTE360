using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc33BasePago : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_concepto_carrera_por_institucion",
                schema: "planilla",
                table: "concepto");

            migrationBuilder.CreateTable(
                name: "credito_fiscal",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dependiente_identificacion = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    respaldo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    propuesto_por = table.Column<long>(type: "bigint", nullable: false),
                    propuesto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_rechazo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_credito_fiscal", x => x.id);
                    table.UniqueConstraint("AK_credito_fiscal_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "cuenta_pago",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    iban_cifrado = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ultimos4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    respaldo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    propuesto_por = table.Column<long>(type: "bigint", nullable: false),
                    propuesto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_rechazo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cuenta_pago", x => x.id);
                    table.UniqueConstraint("AK_cuenta_pago_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "perfil_pago",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    esquema = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    respaldo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    propuesto_por = table.Column<long>(type: "bigint", nullable: false),
                    propuesto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_rechazo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_perfil_pago", x => x.id);
                    table.UniqueConstraint("AK_perfil_pago_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "periodo_pago",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    numero = table.Column<int>(type: "integer", nullable: false),
                    frecuencia = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    desde = table.Column<DateOnly>(type: "date", nullable: false),
                    hasta = table.Column<DateOnly>(type: "date", nullable: false),
                    corte_novedades = table.Column<DateOnly>(type: "date", nullable: false),
                    fecha_pago = table.Column<DateOnly>(type: "date", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    creado_por = table.Column<long>(type: "bigint", nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_periodo_pago", x => x.id);
                    table.UniqueConstraint("AK_periodo_pago_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateIndex(
                name: "ux_concepto_origen_reservado",
                schema: "planilla",
                table: "concepto",
                columns: new[] { "institucion_id", "origen" },
                unique: true,
                filter: "origen <> 'General'");

            migrationBuilder.CreateIndex(
                name: "ix_credito_fiscal_dependiente",
                schema: "planilla",
                table: "credito_fiscal",
                columns: new[] { "institucion_id", "dependiente_identificacion" });

            migrationBuilder.CreateIndex(
                name: "ux_credito_fiscal_una_propuesta",
                schema: "planilla",
                table: "credito_fiscal",
                columns: new[] { "institucion_id", "persona_id", "dependiente_identificacion" },
                unique: true,
                filter: "estado = 'Propuesto'");

            migrationBuilder.CreateIndex(
                name: "ux_cuenta_pago_una_propuesta",
                schema: "planilla",
                table: "cuenta_pago",
                columns: new[] { "institucion_id", "persona_id" },
                unique: true,
                filter: "estado = 'Propuesto'");

            migrationBuilder.CreateIndex(
                name: "ux_perfil_pago_una_propuesta",
                schema: "planilla",
                table: "perfil_pago",
                columns: new[] { "institucion_id", "persona_id" },
                unique: true,
                filter: "estado = 'Propuesto'");

            migrationBuilder.CreateIndex(
                name: "ux_periodo_pago_numero",
                schema: "planilla",
                table: "periodo_pago",
                columns: new[] { "institucion_id", "anio", "numero" },
                unique: true);

            // Origenes nuevos: el salario base y el salario global tambien tienen un unico concepto, de naturaleza Pago.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.concepto DROP CONSTRAINT ck_concepto_origen, DROP CONSTRAINT ck_concepto_carrera_es_pago;
ALTER TABLE planilla.concepto
  ADD CONSTRAINT ck_concepto_origen CHECK (origen IN ('General', 'CarreraProfesional', 'SalarioBase', 'SalarioGlobal')),
  ADD CONSTRAINT ck_concepto_reservado_es_pago CHECK (origen = 'General' OR naturaleza = 'Pago');");

            // Calendario: desde y hasta INCLUSIVOS, sin traslapes ni dias sin cubrir. Tras crearlo solo cambian corte, pago y
            // estado; cerrado, nada.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.periodo_pago
  ADD CONSTRAINT fk_periodo_pago_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT ck_periodo_pago_frecuencia CHECK (frecuencia IN ('Semanal', 'Bisemanal', 'Quincenal', 'Mensual')),
  ADD CONSTRAINT ck_periodo_pago_estado CHECK (estado IN ('Abierto', 'Cerrado')),
  ADD CONSTRAINT ck_periodo_pago_fechas CHECK (hasta >= desde AND corte_novedades >= desde AND corte_novedades <= fecha_pago),
  ADD CONSTRAINT ck_periodo_pago_anio CHECK (anio = EXTRACT(YEAR FROM desde) AND numero >= 1),
  ADD CONSTRAINT ex_periodo_pago_sin_solape EXCLUDE USING gist (institucion_id WITH =, daterange(desde, hasta, '[]') WITH &&);
CREATE FUNCTION planilla.proteger_periodo() RETURNS trigger LANGUAGE plpgsql AS $fn$
DECLARE ultimo date;
BEGIN
    IF TG_OP = 'INSERT' THEN
        SELECT max(hasta) INTO ultimo FROM planilla.periodo_pago WHERE institucion_id = NEW.institucion_id;
        IF ultimo IS NOT NULL AND NEW.desde <> ultimo + 1 THEN
            RAISE EXCEPTION 'periodo_pago: debe iniciar al dia siguiente del ultimo periodo' USING ERRCODE = 'check_violation';
        END IF;
        RETURN NEW;
    END IF;
    IF OLD.estado = 'Cerrado' OR (to_jsonb(NEW) - '{corte_novedades,fecha_pago,estado}'::text[])
        IS DISTINCT FROM (to_jsonb(OLD) - '{corte_novedades,fecha_pago,estado}'::text[]) THEN
        RAISE EXCEPTION 'periodo_pago: solo cambian el corte, la fecha de pago y el estado de un periodo abierto' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;
CREATE TRIGGER tr_periodo_pago BEFORE INSERT OR UPDATE ON planilla.periodo_pago
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_periodo();");

            // Nadie resuelve un insumo sobre sus propios datos, tampoco escribiendo directo en la BD. SECURITY DEFINER: la
            // respuesta no depende de lo que la RLS deje ver en usuario.
            migrationBuilder.Sql(@"
CREATE FUNCTION planilla.impedir_resolver_propio() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $fn$
BEGIN
    IF NEW.resuelto_por IS NOT NULL AND EXISTS (
        SELECT 1 FROM public.usuario u WHERE u.id = NEW.resuelto_por AND u.persona_id = NEW.persona_id) THEN
        RAISE EXCEPTION 'nadie resuelve una solicitud sobre sus propios datos' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;");

            foreach (var t in new[] { "perfil_pago", "cuenta_pago", "credito_fiscal" })
            {
                migrationBuilder.Sql($@"
ALTER TABLE planilla.{t}
  ADD CONSTRAINT fk_{t}_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_{t}_persona FOREIGN KEY (persona_id, institucion_id) REFERENCES public.persona (id, institucion_id),
  ADD CONSTRAINT ck_{t}_estado CHECK (estado IN ('Propuesto', 'Aprobado', 'Rechazado')),
  ADD CONSTRAINT ck_{t}_vigencia CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde),
  ADD CONSTRAINT ck_{t}_respaldo CHECK (btrim(respaldo) <> ''),
  ADD CONSTRAINT ck_{t}_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por),
  ADD CONSTRAINT ck_{t}_resolucion CHECK (estado = 'Propuesto' OR (resuelto_por IS NOT NULL AND resuelto_en IS NOT NULL)),
  ADD CONSTRAINT ck_{t}_motivo CHECK ((estado = 'Rechazado') = (motivo_rechazo IS NOT NULL));
CREATE TRIGGER tr_{t}_aprobado BEFORE UPDATE ON planilla.{t} FOR EACH ROW EXECUTE FUNCTION planilla.proteger_aprobado();
CREATE TRIGGER tr_{t}_rechazado BEFORE UPDATE ON planilla.{t} FOR EACH ROW EXECUTE FUNCTION planilla.proteger_parametro_rechazado();
CREATE TRIGGER tr_{t}_propio BEFORE INSERT OR UPDATE ON planilla.{t} FOR EACH ROW EXECUTE FUNCTION planilla.impedir_resolver_propio();");
            }
            migrationBuilder.Sql(@"
ALTER TABLE planilla.perfil_pago
  ADD CONSTRAINT ck_perfil_pago_esquema CHECK (esquema IN ('Compuesto', 'Global')),
  ADD CONSTRAINT ex_perfil_pago_sin_solape EXCLUDE USING gist (
    institucion_id WITH =, persona_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado');
ALTER TABLE planilla.cuenta_pago
  ADD CONSTRAINT ck_cuenta_pago_ultimos4 CHECK (ultimos4 ~ '^[0-9]{4}$'),
  ADD CONSTRAINT ck_cuenta_pago_cifrada CHECK (iban_cifrado !~* '^CR[0-9]'),
  ADD CONSTRAINT ex_cuenta_pago_sin_solape EXCLUDE USING gist (
    institucion_id WITH =, persona_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado');
ALTER TABLE planilla.credito_fiscal
  ADD CONSTRAINT ck_credito_fiscal_tipo CHECK (tipo IN ('Hijo', 'Conyuge')),
  ADD CONSTRAINT ck_credito_fiscal_identificacion CHECK (dependiente_identificacion ~ '^[A-Z0-9]+$'),
  ADD CONSTRAINT ex_credito_fiscal_sin_solape EXCLUDE USING gist (
    institucion_id WITH =, persona_id WITH =, dependiente_identificacion WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado'),
  ADD CONSTRAINT ex_credito_fiscal_un_conyuge EXCLUDE USING gist (
    institucion_id WITH =, persona_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado' AND tipo = 'Conyuge');");

            // Aislamiento por institucion y DML sin DELETE para el rol de la app.
            foreach (var t in new[] { "periodo_pago", "perfil_pago", "cuenta_pago", "credito_fiscal" })
            {
                migrationBuilder.Sql($"ALTER TABLE planilla.{t} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON planilla.{t} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE ON planilla.{t} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Los conceptos de salario vuelven a General: el origen no existia.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.concepto DISABLE TRIGGER tr_concepto_identidad;
UPDATE planilla.concepto SET origen = 'General' WHERE origen IN ('SalarioBase', 'SalarioGlobal');
ALTER TABLE planilla.concepto ENABLE TRIGGER tr_concepto_identidad;
ALTER TABLE planilla.concepto DROP CONSTRAINT ck_concepto_origen, DROP CONSTRAINT ck_concepto_reservado_es_pago;
ALTER TABLE planilla.concepto
  ADD CONSTRAINT ck_concepto_origen CHECK (origen IN ('General', 'CarreraProfesional')),
  ADD CONSTRAINT ck_concepto_carrera_es_pago CHECK (origen <> 'CarreraProfesional' OR naturaleza = 'Pago');");

            migrationBuilder.DropTable(
                name: "credito_fiscal",
                schema: "planilla");

            migrationBuilder.DropTable(
                name: "cuenta_pago",
                schema: "planilla");

            migrationBuilder.DropTable(
                name: "perfil_pago",
                schema: "planilla");

            migrationBuilder.DropTable(
                name: "periodo_pago",
                schema: "planilla");

            migrationBuilder.DropIndex(
                name: "ux_concepto_origen_reservado",
                schema: "planilla",
                table: "concepto");

            migrationBuilder.CreateIndex(
                name: "ux_concepto_carrera_por_institucion",
                schema: "planilla",
                table: "concepto",
                column: "institucion_id",
                unique: true,
                filter: "origen = 'CarreraProfesional'");

            migrationBuilder.Sql("DROP FUNCTION planilla.proteger_periodo(); DROP FUNCTION planilla.impedir_resolver_propio();");
        }
    }
}
