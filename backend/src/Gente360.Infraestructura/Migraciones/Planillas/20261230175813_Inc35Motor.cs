using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc35Motor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "clase_rebajo",
                schema: "planilla",
                table: "concepto",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "corrida",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    periodo_id = table.Column<long>(type: "bigint", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    total = table.Column<int>(type: "integer", nullable: false),
                    listas = table.Column<int>(type: "integer", nullable: false),
                    version_motor = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    solicitada_por = table.Column<long>(type: "bigint", nullable: false),
                    solicitada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    iniciada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    terminada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    anulada_por = table.Column<long>(type: "bigint", nullable: true),
                    anulada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    intentos = table.Column<int>(type: "integer", nullable: false),
                    proximo_intento_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    codigo_error = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_corrida", x => x.id);
                    table.UniqueConstraint("AK_corrida_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "lote_rebajos",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre_archivo = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    huella = table.Column<string>(type: "character(64)", nullable: false),
                    filas_leidas = table.Column<int>(type: "integer", nullable: false),
                    filas_validas = table.Column<int>(type: "integer", nullable: false),
                    filas_error = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    cargado_por = table.Column<long>(type: "bigint", nullable: false),
                    cargado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_rechazo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lote_rebajos", x => x.id);
                    table.UniqueConstraint("AK_lote_rebajos_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "lote_rebajos_error",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    lote_id = table.Column<long>(type: "bigint", nullable: false),
                    fila = table.Column<int>(type: "integer", nullable: false),
                    columna = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    mensaje = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lote_rebajos_error", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rebajo_persona",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    concepto_id = table.Column<long>(type: "bigint", nullable: false),
                    forma = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monto = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    tasa = table.Column<decimal>(type: "numeric(9,6)", nullable: true),
                    saldo_inicial = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    beneficiario_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    beneficiario_identificacion = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    recibido_en = table.Column<DateOnly>(type: "date", nullable: false),
                    lote_id = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_rebajo_persona", x => x.id);
                    table.UniqueConstraint("AK_rebajo_persona_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "resultado_alerta",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    resultado_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    mensaje = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resultado_alerta", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "resultado_linea",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    resultado_id = table.Column<long>(type: "bigint", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    clase = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    origen = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    @base = table.Column<decimal>(name: "base", type: "numeric(18,2)", nullable: true),
                    cantidad = table.Column<decimal>(type: "numeric(18,6)", nullable: true),
                    tasa = table.Column<decimal>(type: "numeric(9,6)", nullable: true),
                    monto = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    monto_solicitado = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    explicacion = table.Column<string>(type: "text", nullable: false),
                    cotiza = table.Column<bool>(type: "boolean", nullable: false),
                    grava_renta = table.Column<bool>(type: "boolean", nullable: false),
                    suma_aguinaldo = table.Column<bool>(type: "boolean", nullable: false),
                    suma_salario_escolar = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resultado_linea", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "resultado_persona",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    corrida_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    nombramiento_ids = table.Column<string>(type: "text", nullable: false),
                    insumos = table.Column<string>(type: "jsonb", nullable: false),
                    huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    bruto = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    cargas_persona = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    renta = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    otras_rebajas = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    neto = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    cargas_patronales = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    con_error = table.Column<bool>(type: "boolean", nullable: false),
                    codigo_error = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    requiere_revision = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resultado_persona", x => x.id);
                    table.UniqueConstraint("AK_resultado_persona_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_corrida_periodo",
                schema: "planilla",
                table: "corrida",
                columns: new[] { "periodo_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_corrida_en_curso_periodo",
                schema: "planilla",
                table: "corrida",
                columns: new[] { "institucion_id", "periodo_id" },
                unique: true,
                filter: "estado IN ('Pendiente','EnProceso')");

            migrationBuilder.CreateIndex(
                name: "ux_corrida_terminada_periodo",
                schema: "planilla",
                table: "corrida",
                columns: new[] { "institucion_id", "periodo_id" },
                unique: true,
                filter: "estado = 'Terminada'");

            migrationBuilder.CreateIndex(
                name: "ux_lote_rebajos_huella",
                schema: "planilla",
                table: "lote_rebajos",
                columns: new[] { "institucion_id", "huella" },
                unique: true,
                filter: "estado <> 'Rechazado'");

            migrationBuilder.CreateIndex(
                name: "ix_lote_rebajos_error_lote",
                schema: "planilla",
                table: "lote_rebajos_error",
                columns: new[] { "lote_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ix_rebajo_persona_concepto",
                schema: "planilla",
                table: "rebajo_persona",
                columns: new[] { "concepto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ix_rebajo_persona_lote",
                schema: "planilla",
                table: "rebajo_persona",
                columns: new[] { "lote_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ix_rebajo_persona_persona_concepto",
                schema: "planilla",
                table: "rebajo_persona",
                columns: new[] { "institucion_id", "persona_id", "concepto_id" });

            migrationBuilder.CreateIndex(
                name: "ix_resultado_alerta_resultado",
                schema: "planilla",
                table: "resultado_alerta",
                columns: new[] { "resultado_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ix_resultado_linea_resultado",
                schema: "planilla",
                table: "resultado_linea",
                columns: new[] { "resultado_id", "institucion_id", "orden" });

            migrationBuilder.CreateIndex(
                name: "ix_resultado_persona_persona",
                schema: "planilla",
                table: "resultado_persona",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "ux_resultado_persona_corrida_persona",
                schema: "planilla",
                table: "resultado_persona",
                columns: new[] { "corrida_id", "persona_id" },
                unique: true);

            // Clase de rebaja del concepto: obligatoria si la naturaleza es Rebajo, nula en otro caso, y no cambia tras el alta. Los
            // conceptos Rebajo que ya existian quedan Voluntario (la clase menos privilegiada: se aplica al final y no recibe prelacion
            // legal); el backfill corre ANTES de crear el CHECK y el trigger. es_rebajo (columna generada) deja que rebajo_persona
            // apunte solo a conceptos de naturaleza Rebajo de su institucion con una llave foranea, como admite_plus para los pluses.
            migrationBuilder.Sql(@"
UPDATE planilla.concepto SET clase_rebajo = 'Voluntario' WHERE naturaleza = 'Rebajo' AND clase_rebajo IS NULL;
ALTER TABLE planilla.concepto
  ADD CONSTRAINT ck_concepto_clase_rebajo CHECK (
    (naturaleza = 'Rebajo') = (clase_rebajo IS NOT NULL)
    AND (clase_rebajo IS NULL OR clase_rebajo IN ('PensionAlimentaria', 'Embargo', 'Voluntario')));
ALTER TABLE planilla.concepto
  ADD COLUMN es_rebajo boolean GENERATED ALWAYS AS (naturaleza = 'Rebajo') STORED;
ALTER TABLE planilla.concepto
  ADD CONSTRAINT uq_concepto_es_rebajo UNIQUE (id, institucion_id, es_rebajo);
CREATE OR REPLACE FUNCTION planilla.proteger_concepto() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
    IF NEW.codigo IS DISTINCT FROM OLD.codigo OR NEW.naturaleza IS DISTINCT FROM OLD.naturaleza
       OR NEW.origen IS DISTINCT FROM OLD.origen OR NEW.clase_rebajo IS DISTINCT FROM OLD.clase_rebajo
       OR NEW.institucion_id IS DISTINCT FROM OLD.institucion_id OR NEW.creado_por IS DISTINCT FROM OLD.creado_por
       OR NEW.creado_en IS DISTINCT FROM OLD.creado_en THEN
        RAISE EXCEPTION 'concepto: codigo, naturaleza, origen, clase de rebajo y autoria no se modifican' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;");

            // Lotes de carga: la misma huella no se carga dos veces mientras el lote anterior no este rechazado (indice unico parcial).
            migrationBuilder.Sql(@"
ALTER TABLE planilla.lote_rebajos
  ADD CONSTRAINT fk_lote_rebajos_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_lote_rebajos_cargado_por FOREIGN KEY (cargado_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT fk_lote_rebajos_resuelto_por FOREIGN KEY (resuelto_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT ck_lote_rebajos_estado CHECK (estado IN ('Cargado', 'Aprobado', 'Rechazado')),
  ADD CONSTRAINT ck_lote_rebajos_huella CHECK (huella ~ '^[0-9a-f]{64}$'),
  ADD CONSTRAINT ck_lote_rebajos_filas CHECK (filas_leidas >= 0 AND filas_validas >= 0 AND filas_error >= 0 AND filas_validas + filas_error <= filas_leidas),
  ADD CONSTRAINT ck_lote_rebajos_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> cargado_por),
  ADD CONSTRAINT ck_lote_rebajos_resolucion CHECK (estado = 'Cargado' OR (resuelto_por IS NOT NULL AND resuelto_en IS NOT NULL)),
  ADD CONSTRAINT ck_lote_rebajos_motivo CHECK ((estado = 'Rechazado') = (motivo_rechazo IS NOT NULL));
ALTER TABLE planilla.lote_rebajos_error
  ADD CONSTRAINT fk_lote_rebajos_error_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_lote_rebajos_error_lote FOREIGN KEY (lote_id, institucion_id) REFERENCES planilla.lote_rebajos (id, institucion_id),
  ADD CONSTRAINT ck_lote_rebajos_error_fila CHECK (fila > 0);");

            // Rebajas de la persona: mismo bloque que componente_persona (dos personas, aprobado inmutable salvo cerrar su vigencia,
            // rechazado definitivo, nadie resuelve lo propio) + concepto Rebajo de la misma institucion, forma coherente con monto,
            // tasa y saldo. Sin EXCLUDE: varias rebajas del mismo concepto pueden regir a la vez (dos embargos).
            migrationBuilder.Sql(@"
ALTER TABLE planilla.rebajo_persona
  ADD COLUMN concepto_es_rebajo boolean GENERATED ALWAYS AS (true) STORED;
ALTER TABLE planilla.rebajo_persona
  ADD CONSTRAINT fk_rebajo_persona_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_rebajo_persona_persona FOREIGN KEY (persona_id, institucion_id) REFERENCES public.persona (id, institucion_id),
  ADD CONSTRAINT fk_rebajo_persona_concepto FOREIGN KEY (concepto_id, institucion_id, concepto_es_rebajo) REFERENCES planilla.concepto (id, institucion_id, es_rebajo),
  ADD CONSTRAINT fk_rebajo_persona_lote FOREIGN KEY (lote_id, institucion_id) REFERENCES planilla.lote_rebajos (id, institucion_id),
  ADD CONSTRAINT ck_rebajo_persona_estado CHECK (estado IN ('Propuesto', 'Aprobado', 'Rechazado')),
  ADD CONSTRAINT ck_rebajo_persona_vigencia CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde),
  ADD CONSTRAINT ck_rebajo_persona_respaldo CHECK (btrim(respaldo) <> ''),
  ADD CONSTRAINT ck_rebajo_persona_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por),
  ADD CONSTRAINT ck_rebajo_persona_resolucion CHECK (estado = 'Propuesto' OR (resuelto_por IS NOT NULL AND resuelto_en IS NOT NULL)),
  ADD CONSTRAINT ck_rebajo_persona_motivo CHECK ((estado = 'Rechazado') = (motivo_rechazo IS NOT NULL)),
  ADD CONSTRAINT ck_rebajo_persona_forma CHECK (coalesce(
    (forma = 'MontoFijo' AND monto > 0 AND tasa IS NULL)
    OR (forma = 'Porcentaje' AND tasa > 0 AND tasa <= 1 AND monto IS NULL)
    OR (forma = 'ParteEmbargable' AND monto IS NULL AND tasa IS NULL AND saldo_inicial > 0), false)),
  ADD CONSTRAINT ck_rebajo_persona_saldo CHECK (saldo_inicial IS NULL OR saldo_inicial > 0),
  ADD CONSTRAINT ck_rebajo_persona_beneficiario CHECK (btrim(beneficiario_nombre) <> '' AND btrim(beneficiario_identificacion) <> '');
-- Aprobado inmutable salvo cerrar su vigencia. proteger_aprobado() no sirve aqui: compara toda la fila y la columna generada
-- concepto_es_rebajo aun no esta calculada en NEW durante un BEFORE UPDATE (cerrar una rebaja aprobada siempre fallaria).
CREATE FUNCTION planilla.proteger_aprobado_rebajo() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
    IF OLD.estado <> 'Aprobado' THEN RETURN NEW; END IF;
    IF OLD.vigente_hasta IS NULL AND NEW.vigente_hasta IS NOT NULL
       AND (to_jsonb(NEW) - '{vigente_hasta,concepto_es_rebajo}'::text[]) = (to_jsonb(OLD) - '{vigente_hasta,concepto_es_rebajo}'::text[]) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'registro aprobado: solo se puede cerrar su vigencia' USING ERRCODE = 'check_violation';
END $fn$;
CREATE TRIGGER tr_rebajo_persona_aprobado BEFORE UPDATE ON planilla.rebajo_persona FOR EACH ROW EXECUTE FUNCTION planilla.proteger_aprobado_rebajo();
CREATE TRIGGER tr_rebajo_persona_rechazado BEFORE UPDATE ON planilla.rebajo_persona FOR EACH ROW EXECUTE FUNCTION planilla.proteger_parametro_rechazado();
CREATE TRIGGER tr_rebajo_persona_propio BEFORE INSERT OR UPDATE ON planilla.rebajo_persona FOR EACH ROW EXECUTE FUNCTION planilla.impedir_resolver_propio();");

            // Corridas y resultados: llaves compuestas hacia el padre (las FK no respetan RLS) y estados cerrados.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.corrida ALTER COLUMN intentos SET DEFAULT 0;
ALTER TABLE planilla.corrida
  ADD CONSTRAINT fk_corrida_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_corrida_periodo FOREIGN KEY (periodo_id, institucion_id) REFERENCES planilla.periodo_pago (id, institucion_id),
  ADD CONSTRAINT fk_corrida_solicitada_por FOREIGN KEY (solicitada_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT fk_corrida_anulada_por FOREIGN KEY (anulada_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT ck_corrida_estado CHECK (estado IN ('Pendiente', 'EnProceso', 'Terminada', 'Anulada', 'Sustituida', 'Fallida')),
  ADD CONSTRAINT ck_corrida_avance CHECK (total >= 0 AND listas >= 0 AND listas <= total AND intentos >= 0),
  ADD CONSTRAINT ck_corrida_fallida_codigo CHECK (estado <> 'Fallida' OR codigo_error IS NOT NULL),
  ADD CONSTRAINT ck_corrida_anulada_quien CHECK (estado <> 'Anulada' OR (anulada_por IS NOT NULL AND anulada_en IS NOT NULL));
ALTER TABLE planilla.resultado_persona
  ADD CONSTRAINT fk_resultado_persona_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_resultado_persona_corrida FOREIGN KEY (corrida_id, institucion_id) REFERENCES planilla.corrida (id, institucion_id),
  ADD CONSTRAINT fk_resultado_persona_persona FOREIGN KEY (persona_id, institucion_id) REFERENCES public.persona (id, institucion_id),
  ADD CONSTRAINT ck_resultado_persona_error CHECK (con_error = (codigo_error IS NOT NULL));
ALTER TABLE planilla.resultado_linea
  ADD CONSTRAINT fk_resultado_linea_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_resultado_linea_resultado FOREIGN KEY (resultado_id, institucion_id) REFERENCES planilla.resultado_persona (id, institucion_id),
  ADD CONSTRAINT ck_resultado_linea_clase CHECK (clase IN ('Pago', 'CargaPersona', 'Renta', 'Rebajo', 'CargaPatronal'));
ALTER TABLE planilla.resultado_alerta
  ADD CONSTRAINT fk_resultado_alerta_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_resultado_alerta_resultado FOREIGN KEY (resultado_id, institucion_id) REFERENCES planilla.resultado_persona (id, institucion_id);");

            // Resultados inmutables: solo se modifican mientras su corrida esta EnProceso (el worker). Una corrida Terminada, Sustituida,
            // Anulada o Fallida conserva sus resultados tal cual; los cambios de estado son de la fila de corrida, no de los resultados.
            // Sin fila visible de la corrida (otra institucion por RLS) tambien se rechaza: falla cerrada.
            migrationBuilder.Sql(@"
CREATE FUNCTION planilla.proteger_resultado_corrida() RETURNS trigger LANGUAGE plpgsql AS $fn$
DECLARE
    v_estado text;
BEGIN
    IF TG_TABLE_NAME = 'resultado_persona' THEN
        SELECT c.estado INTO v_estado FROM planilla.corrida c WHERE c.id = OLD.corrida_id AND c.institucion_id = OLD.institucion_id;
    ELSE
        SELECT c.estado INTO v_estado
          FROM planilla.resultado_persona r
          JOIN planilla.corrida c ON c.id = r.corrida_id AND c.institucion_id = r.institucion_id
         WHERE r.id = OLD.resultado_id AND r.institucion_id = OLD.institucion_id;
    END IF;
    IF v_estado IS DISTINCT FROM 'EnProceso' THEN
        RAISE EXCEPTION 'resultado de corrida: solo se modifica mientras la corrida esta en proceso' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;
CREATE TRIGGER tr_resultado_persona_inmutable BEFORE UPDATE ON planilla.resultado_persona FOR EACH ROW EXECUTE FUNCTION planilla.proteger_resultado_corrida();
CREATE TRIGGER tr_resultado_linea_inmutable BEFORE UPDATE ON planilla.resultado_linea FOR EACH ROW EXECUTE FUNCTION planilla.proteger_resultado_corrida();
CREATE TRIGGER tr_resultado_alerta_inmutable BEFORE UPDATE ON planilla.resultado_alerta FOR EACH ROW EXECUTE FUNCTION planilla.proteger_resultado_corrida();");

            // Aislamiento por institucion y DML sin DELETE para el rol de la app.
            foreach (var tabla in new[] { "rebajo_persona", "lote_rebajos", "lote_rebajos_error", "corrida", "resultado_persona", "resultado_linea", "resultado_alerta" })
            {
                migrationBuilder.Sql($"ALTER TABLE planilla.{tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON planilla.{tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE ON planilla.{tabla} TO gente360_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Primero los hijos (las llaves foraneas se crearon por SQL).
            foreach (var tabla in new[] { "resultado_alerta", "resultado_linea", "resultado_persona", "corrida", "rebajo_persona", "lote_rebajos_error", "lote_rebajos" })
                migrationBuilder.DropTable(name: tabla, schema: "planilla");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_aprobado_rebajo();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_resultado_corrida();");

            migrationBuilder.Sql(@"
ALTER TABLE planilla.concepto DROP CONSTRAINT uq_concepto_es_rebajo;
ALTER TABLE planilla.concepto DROP COLUMN es_rebajo;
ALTER TABLE planilla.concepto DROP CONSTRAINT ck_concepto_clase_rebajo;
CREATE OR REPLACE FUNCTION planilla.proteger_concepto() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
    IF NEW.codigo IS DISTINCT FROM OLD.codigo OR NEW.naturaleza IS DISTINCT FROM OLD.naturaleza
       OR NEW.origen IS DISTINCT FROM OLD.origen
       OR NEW.institucion_id IS DISTINCT FROM OLD.institucion_id OR NEW.creado_por IS DISTINCT FROM OLD.creado_por
       OR NEW.creado_en IS DISTINCT FROM OLD.creado_en THEN
        RAISE EXCEPTION 'concepto: codigo, naturaleza, origen y autoria no se modifican' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;");

            migrationBuilder.DropColumn(
                name: "clase_rebajo",
                schema: "planilla",
                table: "concepto");
        }
    }
}
