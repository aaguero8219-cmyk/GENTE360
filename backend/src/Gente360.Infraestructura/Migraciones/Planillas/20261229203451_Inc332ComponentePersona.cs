using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc332ComponentePersona : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "componente_persona",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    plus_id = table.Column<long>(type: "bigint", nullable: false),
                    cantidad = table.Column<decimal>(type: "numeric(9,2)", nullable: false),
                    monto = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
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
                    table.PrimaryKey("PK_componente_persona", x => x.id);
                    table.UniqueConstraint("AK_componente_persona_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_componente_persona_plus",
                schema: "planilla",
                table: "componente_persona",
                columns: new[] { "plus_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_componente_persona_una_propuesta",
                schema: "planilla",
                table: "componente_persona",
                columns: new[] { "institucion_id", "persona_id", "plus_id" },
                unique: true,
                filter: "estado = 'Propuesto'");

            // Mismo bloque que los insumos de Inc33BasePago (dos personas, aprobado inmutable salvo cerrar su vigencia, rechazado
            // definitivo, nadie resuelve lo propio) + plus de la misma institucion, cantidad y monto validos, y sin traslape entre
            // aprobados del MISMO plus (pluses distintos conviven).
            migrationBuilder.Sql(@"
ALTER TABLE planilla.componente_persona
  ADD CONSTRAINT fk_componente_persona_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_componente_persona_persona FOREIGN KEY (persona_id, institucion_id) REFERENCES public.persona (id, institucion_id),
  ADD CONSTRAINT fk_componente_persona_plus FOREIGN KEY (plus_id, institucion_id) REFERENCES planilla.plus_salarial (id, institucion_id),
  ADD CONSTRAINT ck_componente_persona_estado CHECK (estado IN ('Propuesto', 'Aprobado', 'Rechazado')),
  ADD CONSTRAINT ck_componente_persona_vigencia CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde),
  ADD CONSTRAINT ck_componente_persona_respaldo CHECK (btrim(respaldo) <> ''),
  ADD CONSTRAINT ck_componente_persona_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por),
  ADD CONSTRAINT ck_componente_persona_resolucion CHECK (estado = 'Propuesto' OR (resuelto_por IS NOT NULL AND resuelto_en IS NOT NULL)),
  ADD CONSTRAINT ck_componente_persona_motivo CHECK ((estado = 'Rechazado') = (motivo_rechazo IS NOT NULL)),
  ADD CONSTRAINT ck_componente_persona_cantidad CHECK (cantidad > 0),
  ADD CONSTRAINT ck_componente_persona_monto CHECK (monto IS NULL OR monto >= 0),
  ADD CONSTRAINT ex_componente_persona_sin_solape EXCLUDE USING gist (
    institucion_id WITH =, persona_id WITH =, plus_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado');
CREATE TRIGGER tr_componente_persona_aprobado BEFORE UPDATE ON planilla.componente_persona FOR EACH ROW EXECUTE FUNCTION planilla.proteger_aprobado();
CREATE TRIGGER tr_componente_persona_rechazado BEFORE UPDATE ON planilla.componente_persona FOR EACH ROW EXECUTE FUNCTION planilla.proteger_parametro_rechazado();
CREATE TRIGGER tr_componente_persona_propio BEFORE INSERT OR UPDATE ON planilla.componente_persona FOR EACH ROW EXECUTE FUNCTION planilla.impedir_resolver_propio();");
            migrationBuilder.Sql("ALTER TABLE planilla.componente_persona ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"CREATE POLICY aislamiento_institucion ON planilla.componente_persona USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON planilla.componente_persona TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "componente_persona",
                schema: "planilla");
        }
    }
}
