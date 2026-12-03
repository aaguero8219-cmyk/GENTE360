using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class Notificaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cursor_notificacion",
                columns: table => new
                {
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    ultima_bitacora_id = table.Column<long>(type: "bigint", nullable: false),
                    fecha_digest = table.Column<DateOnly>(type: "date", nullable: true),
                    fecha_actualizacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cursor_notificacion", x => x.institucion_id);
                    table.ForeignKey(
                        name: "FK_cursor_notificacion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notificacion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    severidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    titulo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    cuerpo = table.Column<string>(type: "text", nullable: false),
                    ruta = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    entidad_tipo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    entidad_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    clave_dedup = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    leida = table.Column<bool>(type: "boolean", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    fecha_leida = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notificacion", x => x.id);
                    table.UniqueConstraint("AK_notificacion_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_notificacion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_notificacion_usuario_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "suscripcion_push",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    endpoint = table.Column<string>(type: "text", nullable: false),
                    clave_p256dh = table.Column<string>(type: "text", nullable: false),
                    clave_auth = table.Column<string>(type: "text", nullable: false),
                    agente = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    activa = table.Column<bool>(type: "boolean", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_suscripcion_push", x => x.id);
                    table.UniqueConstraint("AK_suscripcion_push_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_suscripcion_push_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_suscripcion_push_usuario_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "entrega_notificacion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    notificacion_id = table.Column<long>(type: "bigint", nullable: false),
                    canal = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    intentos = table.Column<int>(type: "integer", nullable: false),
                    ultimo_error = table.Column<string>(type: "text", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    fecha_envio = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_entrega_notificacion", x => x.id);
                    table.UniqueConstraint("AK_entrega_notificacion_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_entrega_notificacion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_entrega_notificacion_notificacion_notificacion_id_instituci~",
                        columns: x => new { x.notificacion_id, x.institucion_id },
                        principalTable: "notificacion",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_entrega_notificacion_institucion_id",
                table: "entrega_notificacion",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_entrega_notificacion_notificacion_id_institucion_id",
                table: "entrega_notificacion",
                columns: new[] { "notificacion_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_notificacion_usuario_id",
                table: "notificacion",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ux_notificacion_institucion_clave",
                table: "notificacion",
                columns: new[] { "institucion_id", "clave_dedup" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_suscripcion_push_usuario_id",
                table: "suscripcion_push",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ux_suscripcion_endpoint",
                table: "suscripcion_push",
                columns: new[] { "institucion_id", "endpoint" },
                unique: true);

            // --- RLS por institucion (mismo patron que el kernel/Plazas) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "notificacion", "entrega_notificacion", "suscripcion_push", "cursor_notificacion" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"
CREATE POLICY aislamiento_institucion ON {tabla}
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
            }
            // notificacion/entrega/cursor: SELECT+INSERT+UPDATE (marcar leida, avanzar cursor, reintentos).
            // suscripcion_push: ademas DELETE (baja de suscripcion por endpoint).
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON notificacion TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON entrega_notificacion TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON suscripcion_push TO gente360_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON cursor_notificacion TO gente360_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cursor_notificacion");

            migrationBuilder.DropTable(
                name: "entrega_notificacion");

            migrationBuilder.DropTable(
                name: "suscripcion_push");

            migrationBuilder.DropTable(
                name: "notificacion");
        }
    }
}
