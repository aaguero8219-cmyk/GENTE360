using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Inc23FechasCursos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_reconocimiento",
                table: "grado_academico",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_reconocimiento",
                table: "capacitacion",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_vencimiento",
                table: "capacitacion",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "fecha_reconocimiento",
                table: "grado_academico");

            migrationBuilder.DropColumn(
                name: "fecha_reconocimiento",
                table: "capacitacion");

            migrationBuilder.DropColumn(
                name: "fecha_vencimiento",
                table: "capacitacion");
        }
    }
}
