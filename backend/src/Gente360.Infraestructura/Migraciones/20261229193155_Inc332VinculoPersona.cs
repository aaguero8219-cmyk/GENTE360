using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <summary>
    /// Inc 33.2 (R11): vinculo usuario-persona confirmado por una custodia de planilla. Mi planilla (/planillas/mi-planilla) exige
    /// persona_id IS NOT NULL AND persona_confirmada_id = persona_id. Los vinculos existentes quedan confirmados (salvo
    /// con clave temporal). Falla cerrada en la base (trigger): toda cuenta nace sin confirmar, y cambiar persona_id,
    /// restablecer la clave o reactivar la cuenta (por cualquier via) deja el vinculo sin confirmar; y
    /// una confirmacion nunca puede apuntar a otra persona que la ligada (CHECK).
    /// </summary>
    public partial class Inc332VinculoPersona : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "persona_confirmada_id",
                table: "usuario",
                type: "bigint",
                nullable: true);

            // Vinculos previos: los hizo administracion antes de esta regla; se respetan como confirmados, salvo con clave
            // temporal (quien administra la conoce y podria entrar como esa persona).
            migrationBuilder.Sql("UPDATE usuario SET persona_confirmada_id = persona_id WHERE persona_id IS NOT NULL AND NOT debe_cambiar_clave;");

            migrationBuilder.Sql("""
                ALTER TABLE usuario ADD CONSTRAINT ck_usuario_persona_confirmada
                    CHECK (persona_confirmada_id IS NULL OR persona_confirmada_id = persona_id);
                """);

            migrationBuilder.Sql("""
                CREATE FUNCTION usuario_vinculo_sin_confirmar() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    -- Toda cuenta nace sin vinculo confirmado; solo una custodia lo confirma (UPDATE aparte).
                    IF TG_OP = 'INSERT' THEN
                        NEW.persona_confirmada_id := NULL;
                    -- Cambio de persona, clave restablecida (pasa a temporal) o reactivacion: se confirma otra vez.
                    ELSIF NEW.persona_id IS DISTINCT FROM OLD.persona_id
                        OR (NEW.debe_cambiar_clave AND NOT OLD.debe_cambiar_clave)
                        OR (NEW.activo AND NOT OLD.activo) THEN
                        NEW.persona_confirmada_id := NULL;
                    END IF;
                    RETURN NEW;
                END;
                $$;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_usuario_vinculo_sin_confirmar
                    BEFORE INSERT OR UPDATE OF persona_id, debe_cambiar_clave, activo ON usuario
                    FOR EACH ROW EXECUTE FUNCTION usuario_vinculo_sin_confirmar();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_usuario_vinculo_sin_confirmar ON usuario;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS usuario_vinculo_sin_confirmar();");
            migrationBuilder.Sql("ALTER TABLE usuario DROP CONSTRAINT IF EXISTS ck_usuario_persona_confirmada;");
            migrationBuilder.DropColumn(
                name: "persona_confirmada_id",
                table: "usuario");
        }
    }
}
