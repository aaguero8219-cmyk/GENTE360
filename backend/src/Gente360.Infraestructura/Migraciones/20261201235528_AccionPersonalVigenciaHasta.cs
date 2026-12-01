using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AccionPersonalVigenciaHasta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "vigencia_hasta_destino",
                table: "solicitud_accion_personal",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "vigencia_hasta_destino",
                table: "solicitud_accion_personal");
        }
    }
}
