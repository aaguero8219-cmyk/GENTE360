using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc38SalarioReconocido : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "salario_reconocido",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    accion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    categoria_salarial_id = table.Column<long>(type: "bigint", nullable: false),
                    nombramiento_id = table.Column<long>(type: "bigint", nullable: false),
                    escala_id = table.Column<long>(type: "bigint", nullable: false),
                    resultado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    esquema_anterior = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    esquema_nuevo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monto_anterior = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    monto_nuevo = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    compuesto_anterior = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    compuesto_proyectado = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    monto_global_categoria = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    rige_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    generado_por = table.Column<long>(type: "bigint", nullable: false),
                    generado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    aplicado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    aplicado_por = table.Column<long>(type: "bigint", nullable: true),
                    anulado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    perfil_anterior_id = table.Column<long>(type: "bigint", nullable: true),
                    perfil_global_id = table.Column<long>(type: "bigint", nullable: true),
                    componentes_cerrados = table.Column<long[]>(type: "bigint[]", nullable: true),
                    restituido_desde = table.Column<DateOnly>(type: "date", nullable: true),
                    motivo_anulacion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    nombramiento_aplicado_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_salario_reconocido", x => x.id);
                    table.UniqueConstraint("AK_salario_reconocido_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "fk_salario_reconocido_escala",
                        columns: x => new { x.escala_id, x.institucion_id },
                        principalSchema: "planilla",
                        principalTable: "escala_salarial",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_salario_reconocido_escala_id_institucion_id",
                schema: "planilla",
                table: "salario_reconocido",
                columns: new[] { "escala_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ix_salario_reconocido_persona",
                schema: "planilla",
                table: "salario_reconocido",
                columns: new[] { "institucion_id", "persona_id", "categoria_salarial_id", "rige_desde" });

            migrationBuilder.CreateIndex(
                name: "ux_salario_reconocido_accion",
                schema: "planilla",
                table: "salario_reconocido",
                column: "accion_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_salario_reconocido_escala_persona",
                schema: "planilla",
                table: "salario_reconocido",
                columns: new[] { "institucion_id", "escala_id", "persona_id", "categoria_salarial_id" },
                unique: true,
                filter: "anulado_en IS NULL");

            // Reglas de BD (Inc 38, diseno 6.2): FK compuestas a public (las FK no respetan RLS: una fila nunca cuelga de una accion,
            // persona o categoria de otra institucion), coherencia resultado/esquemas/montos/explicacion y cierre unico.
            // nombramiento_id es solo referencia (sin FK).
            migrationBuilder.Sql(@"
ALTER TABLE planilla.salario_reconocido
  ADD CONSTRAINT fk_salario_reconocido_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_salario_reconocido_accion FOREIGN KEY (accion_id, institucion_id) REFERENCES public.solicitud_accion_personal (id, institucion_id),
  ADD CONSTRAINT fk_salario_reconocido_persona FOREIGN KEY (persona_id, institucion_id) REFERENCES public.persona (id, institucion_id),
  ADD CONSTRAINT fk_salario_reconocido_categoria FOREIGN KEY (categoria_salarial_id, institucion_id) REFERENCES public.categoria_salarial (id, institucion_id),
  ADD CONSTRAINT ck_salario_reconocido_resultado CHECK (resultado IN ('Aumento', 'AumentoConTraslado', 'SinCambio', 'Congelado')),
  ADD CONSTRAINT ck_salario_reconocido_esquemas CHECK (esquema_anterior IN ('Compuesto', 'Global') AND esquema_nuevo IN ('Compuesto', 'Global')),
  ADD CONSTRAINT ck_salario_reconocido_traslado CHECK (
    (resultado = 'AumentoConTraslado') = (esquema_anterior <> esquema_nuevo)
    AND (resultado <> 'AumentoConTraslado' OR (esquema_anterior = 'Compuesto' AND esquema_nuevo = 'Global'))),
  ADD CONSTRAINT ck_salario_reconocido_montos CHECK (
    monto_anterior > 0 AND monto_nuevo > 0
    AND CASE WHEN resultado IN ('Aumento', 'AumentoConTraslado') THEN monto_nuevo > monto_anterior ELSE monto_nuevo = monto_anterior END),
  ADD CONSTRAINT ck_salario_reconocido_explicacion CHECK (
    resultado NOT IN ('AumentoConTraslado', 'Congelado')
    OR (compuesto_anterior IS NOT NULL AND compuesto_proyectado IS NOT NULL AND monto_global_categoria IS NOT NULL)),
  ADD CONSTRAINT ck_salario_reconocido_cierre CHECK (
    (aplicado_por IS NULL OR aplicado_en IS NOT NULL)
    AND (motivo_anulacion IS NULL OR (anulado_en IS NOT NULL AND btrim(motivo_anulacion) <> ''))
    AND (aplicado_en IS NULL OR anulado_en IS NULL OR motivo_anulacion IS NOT NULL)
    AND (nombramiento_aplicado_id IS NULL OR aplicado_en IS NOT NULL)),
  ADD CONSTRAINT fk_salario_reconocido_perfil_anterior FOREIGN KEY (perfil_anterior_id, institucion_id) REFERENCES planilla.perfil_pago (id, institucion_id),
  ADD CONSTRAINT fk_salario_reconocido_perfil_global FOREIGN KEY (perfil_global_id, institucion_id) REFERENCES planilla.perfil_pago (id, institucion_id),
  ADD CONSTRAINT ck_salario_reconocido_vinculo_traslado CHECK (
    (perfil_anterior_id IS NULL AND perfil_global_id IS NULL AND componentes_cerrados IS NULL AND restituido_desde IS NULL)
    OR (resultado = 'AumentoConTraslado' AND aplicado_en IS NOT NULL
        AND perfil_anterior_id IS NOT NULL AND perfil_global_id IS NOT NULL AND componentes_cerrados IS NOT NULL)),
  ADD CONSTRAINT ck_salario_reconocido_restituido CHECK (restituido_desde IS NULL OR restituido_desde > rige_desde);");

            // Una fila viva (sin aplicar ni anular) solo admite, una vez: (a) aplicarse (aplicado_en y opcionalmente aplicado_por) o
            // (b) anularse (anulado_en), sin tocar ninguna otra columna. Al aplicarse, el traslado a Global fija ademas su vinculo
            // (perfiles y pluses cerrados) y, si ya se acota al tramo ganado, restituido_desde. Aplicada, solo admite UNA vez fijar
            // restituido_desde (el cambio de categoria posterior acota el traslado; decision del usuario del 31-12-2026) o, UNA vez,
            // anularse con motivo (reversion: la persona cambio de categoria en o antes de rige; decision del usuario del
            // 01-01-2027). Anulada, no admite ningun UPDATE.
            migrationBuilder.Sql(@"
CREATE FUNCTION planilla.proteger_salario_reconocido() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.aplicado_en IS NULL AND OLD.anulado_en IS NULL THEN
    IF NEW.aplicado_en IS NOT NULL AND NEW.anulado_en IS NULL
       AND (to_jsonb(NEW) - '{aplicado_en,aplicado_por,nombramiento_aplicado_id,perfil_anterior_id,perfil_global_id,componentes_cerrados,restituido_desde}'::text[])
         = (to_jsonb(OLD) - '{aplicado_en,aplicado_por,nombramiento_aplicado_id,perfil_anterior_id,perfil_global_id,componentes_cerrados,restituido_desde}'::text[]) THEN
      RETURN NEW;
    END IF;
    IF NEW.anulado_en IS NOT NULL AND NEW.aplicado_en IS NULL
       AND (to_jsonb(NEW) - '{anulado_en,motivo_anulacion}'::text[]) = (to_jsonb(OLD) - '{anulado_en,motivo_anulacion}'::text[]) THEN
      RETURN NEW;
    END IF;
  END IF;
  IF OLD.aplicado_en IS NOT NULL AND OLD.anulado_en IS NULL AND OLD.restituido_desde IS NULL AND NEW.restituido_desde IS NOT NULL
     AND (to_jsonb(NEW) - 'restituido_desde') = (to_jsonb(OLD) - 'restituido_desde') THEN
    RETURN NEW;
  END IF;
  IF OLD.aplicado_en IS NOT NULL AND OLD.anulado_en IS NULL AND NEW.anulado_en IS NOT NULL AND NEW.motivo_anulacion IS NOT NULL
     AND (to_jsonb(NEW) - '{anulado_en,motivo_anulacion}'::text[]) = (to_jsonb(OLD) - '{anulado_en,motivo_anulacion}'::text[]) THEN
    RETURN NEW;
  END IF;
  RAISE EXCEPTION 'salario_reconocido: una fila solo admite aplicarse o anularse una vez' USING ERRCODE = 'check_violation';
END $$;
CREATE TRIGGER tr_salario_reconocido_proteger BEFORE UPDATE ON planilla.salario_reconocido FOR EACH ROW EXECUTE FUNCTION planilla.proteger_salario_reconocido();");

            migrationBuilder.Sql("ALTER TABLE planilla.salario_reconocido ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON planilla.salario_reconocido USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON planilla.salario_reconocido TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "salario_reconocido",
                schema: "planilla");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_salario_reconocido();");
        }
    }
}
