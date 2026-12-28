using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc29Pluses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "plus_salarial",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    creado_por = table.Column<long>(type: "bigint", nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_plus_salarial", x => x.id);
                    table.UniqueConstraint("AK_plus_salarial_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "columna_estructura_plus",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    plus_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    tipo_dato = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_columna_estructura_plus", x => x.id);
                    table.ForeignKey(
                        name: "fk_columna_estructura_plus_plus",
                        columns: x => new { x.plus_id, x.institucion_id },
                        principalSchema: "planilla",
                        principalTable: "plus_salarial",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_columna_estructura_plus_plus_id_institucion_id",
                schema: "planilla",
                table: "columna_estructura_plus",
                columns: new[] { "plus_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_columna_estructura_plus_orden",
                schema: "planilla",
                table: "columna_estructura_plus",
                columns: new[] { "institucion_id", "plus_id", "orden" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_plus_salarial_institucion_codigo",
                schema: "planilla",
                table: "plus_salarial",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            // Plus salarial: identidad estable. Codigo con el mismo formato que concepto; una vez creado, codigo/institucion/
            // autoria no cambian (solo descripcion, tipo y activo se corrigen). Sin datos sembrados.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.plus_salarial
  ADD CONSTRAINT fk_plus_salarial_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT ck_plus_salarial_codigo CHECK (codigo ~ '^[A-Z][A-Z0-9_]{1,59}$'),
  ADD CONSTRAINT ck_plus_salarial_descripcion CHECK (btrim(descripcion) <> ''),
  ADD CONSTRAINT ck_plus_salarial_tipo CHECK (tipo IN ('Anios', 'Cantidad', 'Puntos'));
CREATE FUNCTION planilla.proteger_plus_salarial() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
    IF NEW.codigo IS DISTINCT FROM OLD.codigo OR NEW.institucion_id IS DISTINCT FROM OLD.institucion_id
       OR NEW.creado_por IS DISTINCT FROM OLD.creado_por OR NEW.creado_en IS DISTINCT FROM OLD.creado_en THEN
        RAISE EXCEPTION 'plus_salarial: codigo y autoria no se modifican' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $fn$;
CREATE TRIGGER tr_plus_salarial_identidad BEFORE UPDATE ON planilla.plus_salarial
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_plus_salarial();");

            migrationBuilder.Sql(@"
ALTER TABLE planilla.columna_estructura_plus
  ADD CONSTRAINT fk_columna_estructura_plus_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT ck_columna_estructura_plus_nombre CHECK (btrim(nombre) <> ''),
  ADD CONSTRAINT ck_columna_estructura_plus_tipo CHECK (tipo_dato IN ('Numerico', 'Monetario', 'Texto', 'MontoOPorcentaje', 'CantidadDeMontoOPorcentaje')),
  ADD CONSTRAINT ck_columna_estructura_plus_orden CHECK (orden >= 0);");

            // Aislamiento por institucion. plus_salarial sin DELETE; las columnas SI pueden borrarse porque la estructura
            // de un plus se reemplaza completa.
            foreach (var tabla in new[] { "planilla.plus_salarial", "planilla.columna_estructura_plus" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            }
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON planilla.plus_salarial TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON planilla.columna_estructura_plus TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "columna_estructura_plus",
                schema: "planilla");

            migrationBuilder.DropTable(
                name: "plus_salarial",
                schema: "planilla");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_plus_salarial();");
        }
    }
}
