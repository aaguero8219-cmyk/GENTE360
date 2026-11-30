using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AtestadoVerificacionCampos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('atestados','verificar') ON CONFLICT (recurso, accion) DO NOTHING;");

            migrationBuilder.AddColumn<long>(
                name: "creado_por",
                table: "idioma",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "en_revision_por",
                table: "idioma",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_verificacion",
                table: "idioma",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "observacion",
                table: "idioma",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "verificado_por",
                table: "idioma",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "creado_por",
                table: "grado_academico",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "en_revision_por",
                table: "grado_academico",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_verificacion",
                table: "grado_academico",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "observacion",
                table: "grado_academico",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "verificado_por",
                table: "grado_academico",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "creado_por",
                table: "experiencia_laboral",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "en_revision_por",
                table: "experiencia_laboral",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_verificacion",
                table: "experiencia_laboral",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "observacion",
                table: "experiencia_laboral",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "verificado_por",
                table: "experiencia_laboral",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "creado_por",
                table: "certificacion",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "en_revision_por",
                table: "certificacion",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_verificacion",
                table: "certificacion",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "observacion",
                table: "certificacion",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "verificado_por",
                table: "certificacion",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "creado_por",
                table: "capacitacion",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "en_revision_por",
                table: "capacitacion",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_verificacion",
                table: "capacitacion",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "observacion",
                table: "capacitacion",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "verificado_por",
                table: "capacitacion",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso rp USING permiso p WHERE rp.permiso_id = p.id AND p.recurso='atestados' AND p.accion='verificar'; DELETE FROM permiso WHERE recurso='atestados' AND accion='verificar';");

            migrationBuilder.DropColumn(
                name: "creado_por",
                table: "idioma");

            migrationBuilder.DropColumn(
                name: "en_revision_por",
                table: "idioma");

            migrationBuilder.DropColumn(
                name: "fecha_verificacion",
                table: "idioma");

            migrationBuilder.DropColumn(
                name: "observacion",
                table: "idioma");

            migrationBuilder.DropColumn(
                name: "verificado_por",
                table: "idioma");

            migrationBuilder.DropColumn(
                name: "creado_por",
                table: "grado_academico");

            migrationBuilder.DropColumn(
                name: "en_revision_por",
                table: "grado_academico");

            migrationBuilder.DropColumn(
                name: "fecha_verificacion",
                table: "grado_academico");

            migrationBuilder.DropColumn(
                name: "observacion",
                table: "grado_academico");

            migrationBuilder.DropColumn(
                name: "verificado_por",
                table: "grado_academico");

            migrationBuilder.DropColumn(
                name: "creado_por",
                table: "experiencia_laboral");

            migrationBuilder.DropColumn(
                name: "en_revision_por",
                table: "experiencia_laboral");

            migrationBuilder.DropColumn(
                name: "fecha_verificacion",
                table: "experiencia_laboral");

            migrationBuilder.DropColumn(
                name: "observacion",
                table: "experiencia_laboral");

            migrationBuilder.DropColumn(
                name: "verificado_por",
                table: "experiencia_laboral");

            migrationBuilder.DropColumn(
                name: "creado_por",
                table: "certificacion");

            migrationBuilder.DropColumn(
                name: "en_revision_por",
                table: "certificacion");

            migrationBuilder.DropColumn(
                name: "fecha_verificacion",
                table: "certificacion");

            migrationBuilder.DropColumn(
                name: "observacion",
                table: "certificacion");

            migrationBuilder.DropColumn(
                name: "verificado_por",
                table: "certificacion");

            migrationBuilder.DropColumn(
                name: "creado_por",
                table: "capacitacion");

            migrationBuilder.DropColumn(
                name: "en_revision_por",
                table: "capacitacion");

            migrationBuilder.DropColumn(
                name: "fecha_verificacion",
                table: "capacitacion");

            migrationBuilder.DropColumn(
                name: "observacion",
                table: "capacitacion");

            migrationBuilder.DropColumn(
                name: "verificado_por",
                table: "capacitacion");
        }
    }
}
