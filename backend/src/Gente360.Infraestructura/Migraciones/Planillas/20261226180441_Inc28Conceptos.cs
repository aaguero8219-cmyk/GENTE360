using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc28Conceptos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "concepto",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    naturaleza = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    creado_por = table.Column<long>(type: "bigint", nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_concepto", x => x.id);
                    table.UniqueConstraint("AK_concepto_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "concepto_version",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    concepto_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    cotiza = table.Column<bool>(type: "boolean", nullable: false),
                    grava_renta = table.Column<bool>(type: "boolean", nullable: false),
                    suma_aguinaldo = table.Column<bool>(type: "boolean", nullable: false),
                    suma_salario_escolar = table.Column<bool>(type: "boolean", nullable: false),
                    permite_salario_global = table.Column<bool>(type: "boolean", nullable: false),
                    tipo_calculo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    parametro_codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    norma = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    propuesto_por = table.Column<long>(type: "bigint", nullable: false),
                    propuesto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_concepto_version", x => x.id);
                    table.UniqueConstraint("AK_concepto_version_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "fk_concepto_version_concepto",
                        columns: x => new { x.concepto_id, x.institucion_id },
                        principalSchema: "planilla",
                        principalTable: "concepto",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_concepto_institucion_codigo",
                schema: "planilla",
                table: "concepto",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_concepto_version_concepto_id_institucion_id",
                schema: "planilla",
                table: "concepto_version",
                columns: new[] { "concepto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_concepto_version_numero",
                schema: "planilla",
                table: "concepto_version",
                columns: new[] { "institucion_id", "concepto_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_concepto_version_una_propuesta",
                schema: "planilla",
                table: "concepto_version",
                columns: new[] { "institucion_id", "concepto_id" },
                unique: true,
                filter: "estado = 'Propuesto'");

            // Concepto: identidad estable. Codigo con el mismo formato que los parametros, naturaleza acotada y, una vez
            // creado, codigo/naturaleza/institucion/autoria no cambian (cambiarlos alteraria el sentido de versiones ya
            // aprobadas); solo el nombre descriptivo puede corregirse. Sin datos sembrados.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.concepto
  ADD CONSTRAINT fk_concepto_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT ck_concepto_naturaleza CHECK (naturaleza IN ('Pago', 'Rebajo', 'CargaPatronal')),
  ADD CONSTRAINT ck_concepto_codigo CHECK (codigo ~ '^[A-Z][A-Z0-9_]{1,59}$'),
  ADD CONSTRAINT ck_concepto_nombre CHECK (btrim(nombre) <> '');
CREATE FUNCTION planilla.proteger_concepto() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
    IF NEW.codigo IS DISTINCT FROM OLD.codigo OR NEW.naturaleza IS DISTINCT FROM OLD.naturaleza
       OR NEW.institucion_id IS DISTINCT FROM OLD.institucion_id OR NEW.creado_por IS DISTINCT FROM OLD.creado_por
       OR NEW.creado_en IS DISTINCT FROM OLD.creado_en THEN
        RAISE EXCEPTION 'concepto: codigo, naturaleza y autoria no se modifican' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;
CREATE TRIGGER tr_concepto_identidad BEFORE UPDATE ON planilla.concepto
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_concepto();");

            // Version: las MISMAS reglas de BD que parametro_nacional/parametro_institucion, por (institucion_id,
            // concepto_id). Formula no se admite hasta el Inc 30 (que agrega la columna de la formula y amplia el CHECK).
            // Triggers reutilizados (genericos sobre la fila): proteger_aprobado (aprobado inmutable salvo cerrar vigencia)
            // y proteger_parametro_rechazado (rechazado definitivo). Una sola Propuesta por concepto: indice unico parcial.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.concepto_version
  ADD CONSTRAINT fk_concepto_version_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT ck_concepto_version_estado CHECK (estado IN ('Propuesto', 'Aprobado', 'Rechazado')),
  ADD CONSTRAINT ck_concepto_version_tipo_calculo CHECK (tipo_calculo IN ('MontoMensual', 'Porcentaje', 'CantidadPorValor')),
  ADD CONSTRAINT ck_concepto_version_numero CHECK (version >= 1),
  ADD CONSTRAINT ck_concepto_version_orden CHECK (orden >= 0),
  ADD CONSTRAINT ck_concepto_version_vigencia CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde),
  ADD CONSTRAINT ck_concepto_version_norma CHECK (btrim(norma) <> ''),
  ADD CONSTRAINT ck_concepto_version_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por),
  ADD CONSTRAINT ck_concepto_version_resolucion
    CHECK (estado = 'Propuesto' OR (resuelto_por IS NOT NULL AND resuelto_en IS NOT NULL)),
  ADD CONSTRAINT ex_concepto_version_sin_solape EXCLUDE USING gist (
    institucion_id WITH =, concepto_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado');
CREATE TRIGGER tr_concepto_version_aprobado BEFORE UPDATE ON planilla.concepto_version
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_aprobado();
CREATE TRIGGER tr_concepto_version_rechazado BEFORE UPDATE ON planilla.concepto_version
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_parametro_rechazado();");

            // Aislamiento por institucion y DML sin DELETE para el rol de la app.
            foreach (var tabla in new[] { "planilla.concepto", "planilla.concepto_version" })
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
                name: "concepto_version",
                schema: "planilla");

            migrationBuilder.DropTable(
                name: "concepto",
                schema: "planilla");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_concepto();");
        }
    }
}
