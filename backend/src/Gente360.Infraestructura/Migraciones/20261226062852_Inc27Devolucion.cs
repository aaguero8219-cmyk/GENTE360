using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc27Devolucion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "motivo_devolucion",
                table: "solicitud_carrera",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "plazo_devolucion",
                table: "solicitud_carrera",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "conservar_recibo_en_devolucion",
                table: "parametros_carrera",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "motivo_devolucion",
                table: "solicitud_carrera");

            migrationBuilder.DropColumn(
                name: "plazo_devolucion",
                table: "solicitud_carrera");

            migrationBuilder.DropColumn(
                name: "conservar_recibo_en_devolucion",
                table: "parametros_carrera");
        }
    }
}
