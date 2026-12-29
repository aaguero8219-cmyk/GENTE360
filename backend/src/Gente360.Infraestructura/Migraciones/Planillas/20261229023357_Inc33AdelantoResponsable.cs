using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc33AdelantoResponsable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_adelanto",
                schema: "planilla",
                table: "periodo_pago",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "adelanto_quincenal",
                schema: "planilla",
                table: "configuracion_planilla",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "responsable_creditos_id",
                schema: "planilla",
                table: "configuracion_planilla",
                type: "bigint",
                nullable: true);

            // El adelanto es otro pago DEL MISMO periodo mensual: no crea periodos. La vigencia del acceso de la persona
            // responsable la valida la API al designarla y al resolver.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.configuracion_planilla
  ADD CONSTRAINT ck_configuracion_planilla_adelanto CHECK (NOT adelanto_quincenal OR frecuencia_pago IS NOT DISTINCT FROM 'Mensual'),
  ADD CONSTRAINT fk_configuracion_planilla_responsable FOREIGN KEY (responsable_creditos_id) REFERENCES public.usuario (id);
ALTER TABLE planilla.periodo_pago
  ADD CONSTRAINT ck_periodo_pago_adelanto CHECK (fecha_adelanto IS NULL
    OR (frecuencia = 'Mensual' AND fecha_adelanto >= desde AND fecha_adelanto < fecha_pago));");
            migrationBuilder.Sql(ProtegerPeriodo("corte_novedades,fecha_adelanto,fecha_pago,estado"));
        }

        private static string ProtegerPeriodo(string modificables) => $@"
CREATE OR REPLACE FUNCTION planilla.proteger_periodo() RETURNS trigger LANGUAGE plpgsql AS $fn$
DECLARE ultimo date;
BEGIN
    IF TG_OP = 'INSERT' THEN
        SELECT max(hasta) INTO ultimo FROM planilla.periodo_pago WHERE institucion_id = NEW.institucion_id;
        IF ultimo IS NOT NULL AND NEW.desde <> ultimo + 1 THEN
            RAISE EXCEPTION 'periodo_pago: debe iniciar al dia siguiente del ultimo periodo' USING ERRCODE = 'check_violation';
        END IF;
        RETURN NEW;
    END IF;
    IF OLD.estado = 'Cerrado' OR (to_jsonb(NEW) - '{{{modificables}}}'::text[])
        IS DISTINCT FROM (to_jsonb(OLD) - '{{{modificables}}}'::text[]) THEN
        RAISE EXCEPTION 'periodo_pago: solo cambian el corte, las fechas de pago y el estado de un periodo abierto' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;";

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(ProtegerPeriodo("corte_novedades,fecha_pago,estado"));
            migrationBuilder.DropColumn(
                name: "fecha_adelanto",
                schema: "planilla",
                table: "periodo_pago");

            migrationBuilder.DropColumn(
                name: "adelanto_quincenal",
                schema: "planilla",
                table: "configuracion_planilla");

            migrationBuilder.DropColumn(
                name: "responsable_creditos_id",
                schema: "planilla",
                table: "configuracion_planilla");
        }
    }
}
