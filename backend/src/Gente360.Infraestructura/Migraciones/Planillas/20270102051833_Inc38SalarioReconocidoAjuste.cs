using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc38SalarioReconocidoAjuste : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Correctiva e idempotente. Inc38SalarioReconocido se edito en sitio (reversion del traslado) cuando su cuerpo
            // anterior ya se habia aplicado en algunos ambientes: a esos les faltan dos columnas, la regla de cierre nueva y
            // la funcion del disparador. En una base creada con el cuerpo nuevo, esto no cambia nada.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.salario_reconocido
  ADD COLUMN IF NOT EXISTS motivo_anulacion character varying(300) NULL,
  ADD COLUMN IF NOT EXISTS nombramiento_aplicado_id bigint NULL;");

            migrationBuilder.Sql(@"
ALTER TABLE planilla.salario_reconocido DROP CONSTRAINT IF EXISTS ck_salario_reconocido_cierre;
ALTER TABLE planilla.salario_reconocido ADD CONSTRAINT ck_salario_reconocido_cierre CHECK (
    (aplicado_por IS NULL OR aplicado_en IS NOT NULL)
    AND (motivo_anulacion IS NULL OR (anulado_en IS NOT NULL AND btrim(motivo_anulacion) <> ''))
    AND (aplicado_en IS NULL OR anulado_en IS NULL OR motivo_anulacion IS NOT NULL)
    AND (nombramiento_aplicado_id IS NULL OR aplicado_en IS NOT NULL));");

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION planilla.proteger_salario_reconocido() RETURNS trigger LANGUAGE plpgsql AS $$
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
END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Sin efecto: las columnas, la regla y la funcion pertenecen a Inc38SalarioReconocido, que las quita en su Down.
        }
    }
}
