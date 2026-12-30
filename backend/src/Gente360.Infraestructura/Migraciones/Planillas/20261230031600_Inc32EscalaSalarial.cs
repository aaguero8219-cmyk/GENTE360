using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones.Planillas
{
    /// <inheritdoc />
    public partial class Inc32EscalaSalarial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "escala_salarial",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    numero = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_aplicacion = table.Column<DateOnly>(type: "date", nullable: true),
                    aplica_salario_global = table.Column<bool>(type: "boolean", nullable: false),
                    tipo_aumento_profesional = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    valor_aumento_profesional = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    tipo_aumento_no_profesional = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    valor_aumento_no_profesional = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    escala_base_id = table.Column<long>(type: "bigint", nullable: true),
                    resolucion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    creada_por = table.Column<long>(type: "bigint", nullable: false),
                    creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    enviada_por = table.Column<long>(type: "bigint", nullable: true),
                    enviada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resuelta_por = table.Column<long>(type: "bigint", nullable: true),
                    resuelta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_rechazo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    anulada_por = table.Column<long>(type: "bigint", nullable: true),
                    anulada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_escala_salarial", x => x.id);
                    table.UniqueConstraint("AK_escala_salarial_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateTable(
                name: "escala_salarial_linea",
                schema: "planilla",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    escala_id = table.Column<long>(type: "bigint", nullable: false),
                    categoria_salarial_id = table.Column<long>(type: "bigint", nullable: false),
                    profesional = table.Column<bool>(type: "boolean", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monto_base_anterior = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    monto_global_anterior = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    monto_base = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    monto_global = table.Column<decimal>(type: "numeric(14,2)", nullable: true),
                    ajustada_a_mano = table.Column<bool>(type: "boolean", nullable: false),
                    retirada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_escala_salarial_linea", x => x.id);
                    table.UniqueConstraint("AK_escala_salarial_linea_id_institucion_id", x => new { x.id, x.institucion_id });
                });

            migrationBuilder.CreateIndex(
                name: "ux_escala_salarial_abierta",
                schema: "planilla",
                table: "escala_salarial",
                column: "institucion_id",
                unique: true,
                filter: "estado IN ('Borrador','PorAprobar')");

            migrationBuilder.CreateIndex(
                name: "ux_escala_salarial_aprobada_fecha",
                schema: "planilla",
                table: "escala_salarial",
                columns: new[] { "institucion_id", "fecha_aplicacion" },
                unique: true,
                filter: "estado = 'Aprobada'");

            migrationBuilder.CreateIndex(
                name: "ux_escala_salarial_numero",
                schema: "planilla",
                table: "escala_salarial",
                columns: new[] { "institucion_id", "numero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_escala_salarial_linea_categoria",
                schema: "planilla",
                table: "escala_salarial_linea",
                columns: new[] { "categoria_salarial_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "ux_escala_salarial_linea_categoria",
                schema: "planilla",
                table: "escala_salarial_linea",
                columns: new[] { "escala_id", "categoria_salarial_id" },
                unique: true);

            // Reglas de BD (Inc 32): FK compuestas a categoria y a la propia escala (las FK no respetan RLS), CHECK de enums, de dos personas
            // (quien armo o envio no resuelve), de aumentos no negativos y de fecha para enviar, y los triggers de inmutabilidad.
            migrationBuilder.Sql(@"
ALTER TABLE planilla.escala_salarial
  ADD CONSTRAINT fk_escala_salarial_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_escala_salarial_base FOREIGN KEY (escala_base_id, institucion_id) REFERENCES planilla.escala_salarial (id, institucion_id),
  ADD CONSTRAINT fk_escala_salarial_creada_por FOREIGN KEY (creada_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT fk_escala_salarial_enviada_por FOREIGN KEY (enviada_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT fk_escala_salarial_resuelta_por FOREIGN KEY (resuelta_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT fk_escala_salarial_anulada_por FOREIGN KEY (anulada_por) REFERENCES public.usuario (id),
  ADD CONSTRAINT ck_escala_salarial_estado CHECK (estado IN ('Borrador', 'PorAprobar', 'Aprobada', 'Rechazada', 'Anulada')),
  ADD CONSTRAINT ck_escala_salarial_tipo_aumento CHECK (
    (tipo_aumento_profesional IS NULL OR tipo_aumento_profesional IN ('Monto', 'Porcentaje'))
    AND (tipo_aumento_no_profesional IS NULL OR tipo_aumento_no_profesional IN ('Monto', 'Porcentaje'))),
  ADD CONSTRAINT ck_escala_salarial_dos_personas CHECK (
    resuelta_por IS NULL OR (resuelta_por <> creada_por AND resuelta_por IS DISTINCT FROM enviada_por)),
  ADD CONSTRAINT ck_escala_salarial_aumentos CHECK (
    coalesce(valor_aumento_profesional, 0) >= 0 AND coalesce(valor_aumento_no_profesional, 0) >= 0),
  ADD CONSTRAINT ck_escala_salarial_envio CHECK (estado = 'Borrador' OR fecha_aplicacion IS NOT NULL),
  ADD CONSTRAINT ck_escala_salarial_envio_quien CHECK (estado NOT IN ('PorAprobar', 'Aprobada', 'Rechazada') OR (enviada_por IS NOT NULL AND enviada_en IS NOT NULL)),
  ADD CONSTRAINT ck_escala_salarial_resuelta_quien CHECK (estado NOT IN ('Aprobada', 'Rechazada') OR (resuelta_por IS NOT NULL AND resuelta_en IS NOT NULL)),
  ADD CONSTRAINT ck_escala_salarial_anulada_quien CHECK (estado <> 'Anulada' OR (anulada_por IS NOT NULL AND anulada_en IS NOT NULL));
ALTER TABLE planilla.escala_salarial_linea
  ADD CONSTRAINT fk_escala_salarial_linea_institucion FOREIGN KEY (institucion_id) REFERENCES public.institucion (id),
  ADD CONSTRAINT fk_escala_salarial_linea_escala FOREIGN KEY (escala_id, institucion_id) REFERENCES planilla.escala_salarial (id, institucion_id),
  ADD CONSTRAINT fk_escala_salarial_linea_categoria FOREIGN KEY (categoria_salarial_id, institucion_id) REFERENCES public.categoria_salarial (id, institucion_id),
  ADD CONSTRAINT ck_escala_salarial_linea_tipo CHECK (tipo IN ('BaseMasPluses', 'Global'));");

            // Desde PorAprobar el encabezado es inmutable: solo se resuelve (Aprobada/Rechazada) o se anula, tocando unicamente las columnas
            // de la resolucion. Aprobada, Rechazada y Anulada no admiten ningun UPDATE. Las lineas solo se escriben con la escala en Borrador.
            migrationBuilder.Sql(@"
CREATE FUNCTION planilla.proteger_escala() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    cols text[] := ARRAY['estado', 'resuelta_por', 'resuelta_en', 'motivo_rechazo', 'anulada_por', 'anulada_en'];
BEGIN
    IF OLD.estado = 'Borrador' THEN
        IF NEW.estado IN ('Aprobada', 'Rechazada') THEN
            RAISE EXCEPTION 'una escala en borrador se envia a aprobar antes de resolverse' USING ERRCODE = 'check_violation';
        END IF;
        RETURN NEW;
    END IF;
    IF OLD.estado = 'PorAprobar' AND NEW.estado IN ('Aprobada', 'Rechazada', 'Anulada')
       AND (to_jsonb(NEW) - cols) = (to_jsonb(OLD) - cols) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'escala salarial enviada o resuelta: solo se puede aprobar, rechazar o anular' USING ERRCODE = 'check_violation';
END $$;
CREATE TRIGGER tr_escala_salarial_proteger BEFORE UPDATE ON planilla.escala_salarial
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_escala();

CREATE FUNCTION planilla.proteger_linea_escala() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    est text;
BEGIN
    IF TG_OP = 'UPDATE' THEN
        IF NEW.escala_id <> OLD.escala_id OR NEW.institucion_id <> OLD.institucion_id OR NEW.categoria_salarial_id <> OLD.categoria_salarial_id THEN
            RAISE EXCEPTION 'una linea no cambia de escala, institucion ni categoria' USING ERRCODE = 'check_violation';
        END IF;
        SELECT estado INTO est FROM planilla.escala_salarial WHERE id = OLD.escala_id AND institucion_id = OLD.institucion_id;
        IF est IS DISTINCT FROM 'Borrador' THEN
            RAISE EXCEPTION 'las lineas de una escala solo se escriben mientras esta en borrador' USING ERRCODE = 'check_violation';
        END IF;
    END IF;
    SELECT estado INTO est FROM planilla.escala_salarial WHERE id = NEW.escala_id AND institucion_id = NEW.institucion_id;
    IF est IS DISTINCT FROM 'Borrador' THEN
        RAISE EXCEPTION 'las lineas de una escala solo se escriben mientras esta en borrador' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER tr_escala_salarial_linea_proteger BEFORE INSERT OR UPDATE ON planilla.escala_salarial_linea
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_linea_escala();");

            // Aislamiento por institucion y DML sin DELETE para el rol de la app.
            foreach (var tabla in new[] { "planilla.escala_salarial", "planilla.escala_salarial_linea" })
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
                name: "escala_salarial_linea",
                schema: "planilla");

            migrationBuilder.DropTable(
                name: "escala_salarial",
                schema: "planilla");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_linea_escala();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS planilla.proteger_escala();");
        }
    }
}
