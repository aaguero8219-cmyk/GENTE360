using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gente360.Infraestructura.Migraciones
{
    /// <inheritdoc />
    public partial class AccionesPersonal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tipo_aprobacion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_aprobacion", x => x.id);
                    table.UniqueConstraint("AK_tipo_aprobacion_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_tipo_aprobacion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "paso_aprobacion_tipo",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_aprobacion_id = table.Column<long>(type: "bigint", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    aprobador_persona_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paso_aprobacion_tipo", x => x.id);
                    table.UniqueConstraint("AK_paso_aprobacion_tipo_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_paso_aprobacion_tipo_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_paso_aprobacion_tipo_persona_aprobador_persona_id_instituci~",
                        columns: x => new { x.aprobador_persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_paso_aprobacion_tipo_tipo_aprobacion_tipo_aprobacion_id_ins~",
                        columns: x => new { x.tipo_aprobacion_id, x.institucion_id },
                        principalTable: "tipo_aprobacion",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tipo_accion_personal",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    codigo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    clase = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    tipo_aprobacion_id = table.Column<long>(type: "bigint", nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipo_accion_personal", x => x.id);
                    table.UniqueConstraint("AK_tipo_accion_personal_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_tipo_accion_personal_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_tipo_accion_personal_tipo_aprobacion_tipo_aprobacion_id_ins~",
                        columns: x => new { x.tipo_aprobacion_id, x.institucion_id },
                        principalTable: "tipo_aprobacion",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "solicitud_accion_personal",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_accion_personal_id = table.Column<long>(type: "bigint", nullable: false),
                    puesto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    clase = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    especialidad = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    unidad_id = table.Column<long>(type: "bigint", nullable: true),
                    jornada = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    condicion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_efectiva = table.Column<DateOnly>(type: "date", nullable: false),
                    numero_accion_personal = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    justificacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    nivel_actual = table.Column<int>(type: "integer", nullable: false),
                    solicitado_por = table.Column<long>(type: "bigint", nullable: false),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_resolucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_rechazo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    nombramiento_resultante_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitud_accion_personal", x => x.id);
                    table.UniqueConstraint("AK_solicitud_accion_personal_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_solicitud_accion_personal_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_solicitud_accion_personal_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_solicitud_accion_personal_tipo_accion_personal_tipo_accion_~",
                        columns: x => new { x.tipo_accion_personal_id, x.institucion_id },
                        principalTable: "tipo_accion_personal",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_solicitud_accion_personal_unidad_unidad_id_institucion_id",
                        columns: x => new { x.unidad_id, x.institucion_id },
                        principalTable: "unidad",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "aprobacion_accion",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    solicitud_id = table.Column<long>(type: "bigint", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    aprobador_persona_id = table.Column<long>(type: "bigint", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    resuelto_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_aprobacion_accion", x => x.id);
                    table.UniqueConstraint("AK_aprobacion_accion_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_aprobacion_accion_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_aprobacion_accion_persona_aprobador_persona_id_institucion_~",
                        columns: x => new { x.aprobador_persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_aprobacion_accion_solicitud_accion_personal_solicitud_id_in~",
                        columns: x => new { x.solicitud_id, x.institucion_id },
                        principalTable: "solicitud_accion_personal",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_accion_aprobador_persona_id_institucion_id",
                table: "aprobacion_accion",
                columns: new[] { "aprobador_persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_accion_institucion_id",
                table: "aprobacion_accion",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_aprobacion_accion_solicitud_id_institucion_id_orden",
                table: "aprobacion_accion",
                columns: new[] { "solicitud_id", "institucion_id", "orden" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_paso_aprobacion_tipo_aprobador_persona_id_institucion_id",
                table: "paso_aprobacion_tipo",
                columns: new[] { "aprobador_persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_paso_aprobacion_tipo_institucion_id",
                table: "paso_aprobacion_tipo",
                column: "institucion_id");

            migrationBuilder.CreateIndex(
                name: "IX_paso_aprobacion_tipo_tipo_aprobacion_id_institucion_id_orden",
                table: "paso_aprobacion_tipo",
                columns: new[] { "tipo_aprobacion_id", "institucion_id", "orden" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_accion_personal_institucion_id_estado",
                table: "solicitud_accion_personal",
                columns: new[] { "institucion_id", "estado" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_accion_personal_institucion_id_persona_id",
                table: "solicitud_accion_personal",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_accion_personal_persona_id_institucion_id",
                table: "solicitud_accion_personal",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_accion_personal_tipo_accion_personal_id_instituci~",
                table: "solicitud_accion_personal",
                columns: new[] { "tipo_accion_personal_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitud_accion_personal_unidad_id_institucion_id",
                table: "solicitud_accion_personal",
                columns: new[] { "unidad_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tipo_accion_personal_institucion_id_codigo",
                table: "tipo_accion_personal",
                columns: new[] { "institucion_id", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tipo_accion_personal_tipo_aprobacion_id_institucion_id",
                table: "tipo_accion_personal",
                columns: new[] { "tipo_aprobacion_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tipo_aprobacion_institucion_id",
                table: "tipo_aprobacion",
                column: "institucion_id");

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "tipo_aprobacion", "paso_aprobacion_tipo", "tipo_accion_personal", "solicitud_accion_personal", "aprobacion_accion" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('acciones-personal','configurar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'acciones-personal' AND accion = 'configurar');");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'acciones-personal' AND accion = 'configurar';");
            migrationBuilder.DropTable(
                name: "aprobacion_accion");

            migrationBuilder.DropTable(
                name: "paso_aprobacion_tipo");

            migrationBuilder.DropTable(
                name: "solicitud_accion_personal");

            migrationBuilder.DropTable(
                name: "tipo_accion_personal");

            migrationBuilder.DropTable(
                name: "tipo_aprobacion");
        }
    }
}
