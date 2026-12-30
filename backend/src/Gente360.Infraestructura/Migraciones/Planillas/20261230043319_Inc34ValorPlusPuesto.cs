using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc34ValorPlusPuesto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_plus_puesto_id_institucion_id",
                schema: "planilla",
                table: "plus_puesto",
                columns: new[] { "id", "institucion_id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_columna_estructura_plus_id_institucion_id",
                schema: "planilla",
                table: "columna_estructura_plus",
                columns: new[] { "id", "institucion_id" });

            migrationBuilder.CreateTable(
                name: "valor_plus_puesto",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    plus_puesto_id = table.Column<long>(type: "bigint", nullable: false),
                    columna_id = table.Column<long>(type: "bigint", nullable: false),
                    modo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    valor_numero = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    valor_texto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    registrado_por = table.Column<long>(type: "bigint", nullable: false),
                    registrado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cerrado_por = table.Column<long>(type: "bigint", nullable: true),
                    cerrado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_valor_plus_puesto", x => x.id);
                    table.ForeignKey(
                        name: "fk_valor_plus_puesto_asignacion",
                        columns: x => new { x.plus_puesto_id, x.institucion_id },
                        principalSchema: "planilla",
                        principalTable: "plus_puesto",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_valor_plus_puesto_columna",
                        columns: x => new { x.columna_id, x.institucion_id },
                        principalSchema: "planilla",
                        principalTable: "columna_estructura_plus",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_valor_plus_puesto_asignacion",
                schema: "planilla",
                table: "valor_plus_puesto",
                columns: new[] { "institucion_id", "plus_puesto_id" });

            migrationBuilder.CreateIndex(
                name: "IX_valor_plus_puesto_columna_id_institucion_id",
                schema: "planilla",
                table: "valor_plus_puesto",
                columns: new[] { "columna_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_valor_plus_puesto_plus_puesto_id_institucion_id",
                schema: "planilla",
                table: "valor_plus_puesto",
                columns: new[] { "plus_puesto_id", "institucion_id" });

            // Valor de una columna de plus por puesto, con vigencia [desde, hasta) (hasta EXCLUSIVO; hasta = desde = anulado, rango
            // vacio que no choca). La coherencia valor/TipoDato y que la columna sea del plus de la asignacion las valida el servicio.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(@"
ALTER TABLE planilla.valor_plus_puesto
  ADD CONSTRAINT fk_valor_plus_puesto_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT ck_valor_plus_puesto_un_valor CHECK ((valor_numero IS NULL) <> (valor_texto IS NULL)),
  ADD CONSTRAINT ck_valor_plus_puesto_texto CHECK (valor_texto IS NULL OR (btrim(valor_texto) <> '' AND char_length(valor_texto) <= 200)),
  ADD CONSTRAINT ck_valor_plus_puesto_modo CHECK (modo IS NULL OR (modo IN ('Monto', 'Porcentaje') AND valor_numero IS NOT NULL)),
  ADD CONSTRAINT ck_valor_plus_puesto_porcentaje CHECK (modo IS DISTINCT FROM 'Porcentaje' OR (valor_numero > 0 AND valor_numero <= 100)),
  ADD CONSTRAINT ck_valor_plus_puesto_vigencia CHECK (vigente_hasta IS NULL OR vigente_hasta >= vigente_desde),
  ADD CONSTRAINT ck_valor_plus_puesto_cierre CHECK (
    (vigente_hasta IS NULL AND cerrado_por IS NULL AND cerrado_en IS NULL)
    OR (vigente_hasta IS NOT NULL AND cerrado_por IS NOT NULL AND cerrado_en IS NOT NULL)),
  ADD CONSTRAINT ex_valor_plus_puesto_sin_solape EXCLUDE USING gist (
    institucion_id WITH =, plus_puesto_id WITH =, columna_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&);");

            // Una fila solo admite cerrarse: vigente_hasta, cerrado_por y cerrado_en pasan de nulo a valor y nada mas cambia.
            // Excepcion: un cierre cuya fecha aun no llega (vigente_hasta posterior a hoy en Costa Rica) puede ADELANTARSE
            // (nunca posponerse ni dejar el rango invertido); lo que ya rigio no se reescribe.
            migrationBuilder.Sql(@"
CREATE FUNCTION planilla.proteger_valor_plus_puesto() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF (OLD.vigente_hasta IS NOT NULL OR OLD.cerrado_por IS NOT NULL OR OLD.cerrado_en IS NOT NULL)
     AND NOT (OLD.vigente_hasta IS NOT NULL
              AND OLD.vigente_hasta > (now() AT TIME ZONE 'America/Costa_Rica')::date
              AND NEW.vigente_hasta IS NOT NULL
              AND NEW.vigente_hasta < OLD.vigente_hasta
              AND NEW.vigente_hasta >= NEW.vigente_desde
              AND NEW.cerrado_por IS NOT NULL
              AND NEW.cerrado_en IS NOT NULL) THEN
    RAISE EXCEPTION 'valor_plus_puesto: una fila solo admite cerrarse' USING ERRCODE = 'check_violation';
  END IF;
  IF NEW.id IS DISTINCT FROM OLD.id
     OR NEW.institucion_id IS DISTINCT FROM OLD.institucion_id
     OR NEW.plus_puesto_id IS DISTINCT FROM OLD.plus_puesto_id
     OR NEW.columna_id IS DISTINCT FROM OLD.columna_id
     OR NEW.modo IS DISTINCT FROM OLD.modo
     OR NEW.valor_numero IS DISTINCT FROM OLD.valor_numero
     OR NEW.valor_texto IS DISTINCT FROM OLD.valor_texto
     OR NEW.vigente_desde IS DISTINCT FROM OLD.vigente_desde
     OR NEW.registrado_por IS DISTINCT FROM OLD.registrado_por
     OR NEW.registrado_en IS DISTINCT FROM OLD.registrado_en THEN
    RAISE EXCEPTION 'valor_plus_puesto: una fila solo admite cerrarse' USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER tr_valor_plus_puesto_inmutable BEFORE UPDATE ON planilla.valor_plus_puesto FOR EACH ROW EXECUTE FUNCTION planilla.proteger_valor_plus_puesto();");

            migrationBuilder.Sql("ALTER TABLE planilla.valor_plus_puesto ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON planilla.valor_plus_puesto USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON planilla.valor_plus_puesto TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "valor_plus_puesto",
                schema: "planilla");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_valor_plus_puesto();");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_plus_puesto_id_institucion_id",
                schema: "planilla",
                table: "plus_puesto");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_columna_estructura_plus_id_institucion_id",
                schema: "planilla",
                table: "columna_estructura_plus");
        }
    }
}
