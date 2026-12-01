using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <summary>
    /// Un nivel de la cadena de aprobacion admite varias personas: la unicidad pasa de (tipo, orden) a (tipo, orden, persona).
    /// </summary>
    [DbContext(typeof(Gente360DbContext))]
    [Migration("20261201230000_AccionesPersonalPasosMultiPersona")]
    public partial class AccionesPersonalPasosMultiPersona : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_paso_aprobacion_tipo_tipo_aprobacion_id_institucion_id_orden", table: "paso_aprobacion_tipo");
            migrationBuilder.CreateIndex(
                name: "IX_paso_aprob_tipo_inst_orden_aprobador",
                table: "paso_aprobacion_tipo",
                columns: new[] { "tipo_aprobacion_id", "institucion_id", "orden", "aprobador_persona_id" },
                unique: true);

            migrationBuilder.DropIndex(name: "IX_aprobacion_accion_solicitud_id_institucion_id_orden", table: "aprobacion_accion");
            migrationBuilder.CreateIndex(
                name: "IX_aprob_accion_sol_inst_orden_aprobador",
                table: "aprobacion_accion",
                columns: new[] { "solicitud_id", "institucion_id", "orden", "aprobador_persona_id" },
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_paso_aprob_tipo_inst_orden_aprobador", table: "paso_aprobacion_tipo");
            migrationBuilder.CreateIndex(
                name: "IX_paso_aprobacion_tipo_tipo_aprobacion_id_institucion_id_orden",
                table: "paso_aprobacion_tipo",
                columns: new[] { "tipo_aprobacion_id", "institucion_id", "orden" },
                unique: true);

            migrationBuilder.DropIndex(name: "IX_aprob_accion_sol_inst_orden_aprobador", table: "aprobacion_accion");
            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_accion_solicitud_id_institucion_id_orden",
                table: "aprobacion_accion",
                columns: new[] { "solicitud_id", "institucion_id", "orden" },
                unique: true);
        }
    }
}
