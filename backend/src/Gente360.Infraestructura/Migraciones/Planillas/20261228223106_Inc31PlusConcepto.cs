using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc31PlusConcepto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "concepto_id",
                schema: "planilla",
                table: "plus_salarial",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origen",
                schema: "planilla",
                table: "concepto",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValueSql: "'General'");

            migrationBuilder.CreateIndex(
                name: "ix_plus_salarial_concepto",
                schema: "planilla",
                table: "plus_salarial",
                columns: new[] { "concepto_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_concepto_carrera_por_institucion",
                schema: "planilla",
                table: "concepto",
                column: "institucion_id",
                unique: true,
                filter: "origen = 'CarreraProfesional'");

            // Los conceptos existentes quedan General. El origen es parte de la identidad: no cambia tras el alta.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.concepto
  ADD CONSTRAINT ck_concepto_origen CHECK (origen IN ('General', 'CarreraProfesional')),
  ADD CONSTRAINT ck_concepto_carrera_es_pago CHECK (origen <> 'CarreraProfesional' OR naturaleza = 'Pago');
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

            // Un plus solo puede apuntar a un concepto de SU institucion, de naturaleza Pago y de origen General. Se logra con
            // una llave foranea (no con un trigger, que dos transacciones simultaneas podrian burlar): admite_plus se calcula
            // en concepto y el plus exige siempre el valor true. Con concepto_id nulo la llave no se evalua.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.concepto
  ADD COLUMN admite_plus boolean GENERATED ALWAYS AS (origen = 'General' AND naturaleza = 'Pago') STORED;
ALTER TABLE planilla.concepto
  ADD CONSTRAINT uq_concepto_admite_plus UNIQUE (id, institucion_id, admite_plus);
ALTER TABLE planilla.plus_salarial
  ADD COLUMN concepto_admite_plus boolean GENERATED ALWAYS AS (true) STORED;
ALTER TABLE planilla.plus_salarial
  ADD CONSTRAINT fk_plus_salarial_concepto FOREIGN KEY (concepto_id, institucion_id, concepto_admite_plus)
    REFERENCES planilla.concepto (id, institucion_id, admite_plus);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
ALTER TABLE planilla.plus_salarial DROP CONSTRAINT fk_plus_salarial_concepto;
ALTER TABLE planilla.plus_salarial DROP COLUMN concepto_admite_plus;
ALTER TABLE planilla.concepto DROP CONSTRAINT uq_concepto_admite_plus;
ALTER TABLE planilla.concepto DROP COLUMN admite_plus;
ALTER TABLE planilla.concepto DROP CONSTRAINT ck_concepto_carrera_es_pago, DROP CONSTRAINT ck_concepto_origen;
CREATE OR REPLACE FUNCTION planilla.proteger_concepto() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
    IF NEW.codigo IS DISTINCT FROM OLD.codigo OR NEW.naturaleza IS DISTINCT FROM OLD.naturaleza
       OR NEW.institucion_id IS DISTINCT FROM OLD.institucion_id OR NEW.creado_por IS DISTINCT FROM OLD.creado_por
       OR NEW.creado_en IS DISTINCT FROM OLD.creado_en THEN
        RAISE EXCEPTION 'concepto: codigo, naturaleza y autoria no se modifican' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;");

            migrationBuilder.DropIndex(
                name: "ix_plus_salarial_concepto",
                schema: "planilla",
                table: "plus_salarial");

            migrationBuilder.DropIndex(
                name: "ux_concepto_carrera_por_institucion",
                schema: "planilla",
                table: "concepto");

            migrationBuilder.DropColumn(
                name: "concepto_id",
                schema: "planilla",
                table: "plus_salarial");

            migrationBuilder.DropColumn(
                name: "origen",
                schema: "planilla",
                table: "concepto");
        }
    }
}
