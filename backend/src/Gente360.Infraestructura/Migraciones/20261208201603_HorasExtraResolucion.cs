using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class HorasExtraResolucion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_resolucion",
                table: "solicitud_hora_extra",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "motivo_rechazo",
                table: "solicitud_hora_extra",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "resuelto_por",
                table: "solicitud_hora_extra",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "fecha_resolucion",
                table: "solicitud_hora_extra");

            migrationBuilder.DropColumn(
                name: "motivo_rechazo",
                table: "solicitud_hora_extra");

            migrationBuilder.DropColumn(
                name: "resuelto_por",
                table: "solicitud_hora_extra");
        }
    }
}
