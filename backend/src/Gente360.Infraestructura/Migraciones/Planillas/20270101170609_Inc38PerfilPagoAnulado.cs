using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc38PerfilPagoAnulado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "anulado_en",
                schema: "planilla",
                table: "perfil_pago",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "anulado_por",
                schema: "planilla",
                table: "perfil_pago",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "motivo_anulacion",
                schema: "planilla",
                table: "perfil_pago",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            // Decision del usuario (2027-01-01): un perfil de pago Aprobado solo se anula por la reversion de un traslado a salario
            // global (la persona ya no estaba en la categoria en la fecha de rige). Solo agrega: las filas existentes quedan como
            // estan (anulacion nula). El estado Anulado deja de contar en la exclusion ex_perfil_pago_sin_solape (filtra Aprobado).
            migrationBuilder.Sql(@"
ALTER TABLE planilla.perfil_pago
  DROP CONSTRAINT ck_perfil_pago_estado,
  ADD CONSTRAINT ck_perfil_pago_estado CHECK (estado IN ('Propuesto', 'Aprobado', 'Rechazado', 'Anulado')),
  ADD CONSTRAINT ck_perfil_pago_anulacion CHECK (CASE WHEN estado = 'Anulado'
    THEN anulado_en IS NOT NULL AND motivo_anulacion IS NOT NULL AND btrim(motivo_anulacion) <> ''
    ELSE anulado_en IS NULL AND anulado_por IS NULL AND motivo_anulacion IS NULL END);");

            // Reemplaza, SOLO en perfil_pago, la proteccion generica proteger_aprobado (que sigue igual para las demas tablas):
            // lo mismo que aquella (aprobado inmutable salvo cerrar su vigencia una vez) y ademas Aprobado -> Anulado una sola vez,
            // sin tocar ninguna otra columna; nunca se inserta Anulado ni se anula desde otro estado; Anulado es definitivo.
            // Revision M-1: solo se anula el Global ABIERTO de un traslado cuya fila de salario_reconocido (misma institucion,
            // persona y rige) ya esta aplicada y anulada: la reversion anula primero la fila y despues el Global. No es SECURITY
            // DEFINER: la consulta cruzada ve solo las filas de la institucion de la sesion (RLS).
            migrationBuilder.Sql(@"
CREATE FUNCTION planilla.proteger_perfil_pago() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF TG_OP = 'INSERT' THEN
    IF NEW.estado = 'Anulado' THEN
      RAISE EXCEPTION 'perfil_pago: un perfil solo se anula desde Aprobado' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
  END IF;
  IF OLD.estado = 'Anulado' THEN
    RAISE EXCEPTION 'perfil_pago: un perfil anulado es definitivo y no se modifica' USING ERRCODE = 'check_violation';
  END IF;
  IF NEW.estado = 'Anulado' THEN
    IF OLD.estado = 'Aprobado' AND OLD.esquema = 'Global' AND OLD.vigente_hasta IS NULL
       AND EXISTS (SELECT 1 FROM planilla.salario_reconocido r
                   WHERE r.perfil_global_id = OLD.id AND r.institucion_id = OLD.institucion_id AND r.persona_id = OLD.persona_id
                     AND r.resultado = 'AumentoConTraslado' AND r.rige_desde = OLD.vigente_desde
                     AND r.aplicado_en IS NOT NULL AND r.anulado_en IS NOT NULL)
       AND (to_jsonb(NEW) - '{estado,anulado_en,anulado_por,motivo_anulacion}'::text[])
         = (to_jsonb(OLD) - '{estado,anulado_en,anulado_por,motivo_anulacion}'::text[]) THEN
      RETURN NEW;
    END IF;
    RAISE EXCEPTION 'perfil_pago: solo se anula el perfil global abierto de un traslado revertido, sin cambiar nada mas' USING ERRCODE = 'check_violation';
  END IF;
  IF OLD.estado <> 'Aprobado' THEN RETURN NEW; END IF;
  IF OLD.vigente_hasta IS NULL AND NEW.vigente_hasta IS NOT NULL
     AND (to_jsonb(NEW) - 'vigente_hasta') = (to_jsonb(OLD) - 'vigente_hasta') THEN
    RETURN NEW;
  END IF;
  RAISE EXCEPTION 'registro aprobado: solo se puede cerrar su vigencia' USING ERRCODE = 'check_violation';
END $$;
DROP TRIGGER tr_perfil_pago_aprobado ON planilla.perfil_pago;
CREATE TRIGGER tr_perfil_pago_aprobado BEFORE INSERT OR UPDATE ON planilla.perfil_pago FOR EACH ROW EXECUTE FUNCTION planilla.proteger_perfil_pago();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restaura exactamente lo de Inc33BasePago; falla claro si ya hay perfiles anulados (no se pueden representar).
            migrationBuilder.Sql(@"
DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM planilla.perfil_pago WHERE estado = 'Anulado') THEN
    RAISE EXCEPTION 'No se puede revertir Inc38PerfilPagoAnulado: hay perfiles de pago anulados.';
  END IF;
END $$;
DROP TRIGGER tr_perfil_pago_aprobado ON planilla.perfil_pago;
CREATE TRIGGER tr_perfil_pago_aprobado BEFORE UPDATE ON planilla.perfil_pago FOR EACH ROW EXECUTE FUNCTION planilla.proteger_aprobado();
DROP FUNCTION planilla.proteger_perfil_pago();
ALTER TABLE planilla.perfil_pago
  DROP CONSTRAINT ck_perfil_pago_anulacion,
  DROP CONSTRAINT ck_perfil_pago_estado,
  ADD CONSTRAINT ck_perfil_pago_estado CHECK (estado IN ('Propuesto', 'Aprobado', 'Rechazado'));");

            migrationBuilder.DropColumn(
                name: "anulado_en",
                schema: "planilla",
                table: "perfil_pago");

            migrationBuilder.DropColumn(
                name: "anulado_por",
                schema: "planilla",
                table: "perfil_pago");

            migrationBuilder.DropColumn(
                name: "motivo_anulacion",
                schema: "planilla",
                table: "perfil_pago");
        }
    }
}
