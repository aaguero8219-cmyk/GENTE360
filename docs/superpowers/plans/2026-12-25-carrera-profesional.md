# Carrera Profesional (Inc 27) — Plan de implementación

> **Para ejecutores agénticos:** SUB-SKILL REQUERIDA: usar superpowers:subagent-driven-development (recomendado) o superpowers:executing-plans para implementar este plan tarea por tarea. Los pasos usan sintaxis de checkbox (`- [ ]`).

**Goal:** Construir el motor de puntos de carrera profesional (incentivo Ley 9635) en Gente 360: reconoce puntos por atestados verificados, fija rige/vencimiento, cierra automáticamente, avisa, y entrega novedades a planilla. No paga.

**Architecture:** Tres registros separados (atestado permanente ya existente / `ReconocimientoCarrera` con plazo / `NovedadCarrera` a planilla). Reglas versionadas por configuración (`ReglaCarrera`, `ValorPuntoCarrera`, `ParametrosCarrera`). Worker diario para vencimientos y avisos. Firma RUBRICA y step-up reutilizados. La Resolución es la `SolicitudCarrera` resuelta+firmada.

**Tech Stack:** .NET 10 Minimal API + EF Core 10 + Npgsql/PostgreSQL (RLS nativa), Angular 22 standalone + signals, QuestPDF, xUnit + Testcontainers, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-25-carrera-profesional-design.md` (y el análisis normativo en `docs/integracion/2026-12-25-carrera-profesional-analisis-normativo.md`).

## Global Constraints

- **Encoding:** en literales C# y templates `.ts` NUNCA tildes/ñ literales → `\uXXXX`. En `.md`/`.json` sí. HTML en strings → entidades HTML.
- **BD:** EF Core migraciones. Toda tabla nueva: `institucion_id`, PK compuesta `(id, institucion_id)`, `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY aislamiento_institucion ... USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`, `GRANT ... TO gente360_app`. Plantilla: `Inc26*`.
- **Inmutabilidad:** bitácora = único append-only (`SELECT, INSERT`). `ReconocimientoCarrera`/`NovedadCarrera` = agregados con estado (`SELECT, INSERT, UPDATE`, sin DELETE); los hechos resueltos (puntos, rige, `ReglaAplicadaId`, `ValorPuntoSnapshot`) no cambian — garantizado por invariante de dominio + prueba.
- **Secretos:** solo config/user-secrets. RUBRICA solo vía `IClienteRubrica` y si `RubricaOpciones.Habilitado`.
- **Separación de deberes:** quien estudia ≠ quien resuelve; nadie resuelve el propio caso (403).
- **Permisos** sembrados en migración `INSERT ... ON CONFLICT (recurso, accion) DO NOTHING`. Autorización por permiso+institución y luego alcance (`AlcanceHelper`); fuera de alcance → 404. La persona funcionaria ve/tramita lo propio sin permiso extra.
- **Planilla (decisión del usuario):** Gente 360 define el CSV. **Migración:** siembra desde `FechaReconocimiento`/`FechaVencimiento` existentes + CSV externo.
- **Régimen inicial IFAM:** Decreto 42945-H (Autoridad Presupuestaria). Reglas como datos.
- **Pruebas:** xUnit + Testcontainers con test de no-fuga por institución para CADA tabla nueva; Vitest + build en el front.

## Review Focus

- **Reconocimiento único:** solicitar dos veces el mismo atestado (aun vencido) → rechazo que enlaza el original. Test en T10/T13.
- **Idempotencia del cierre diario:** si el worker no corre un día y corre al siguiente, cierra lo pendiente con la fecha correcta sin duplicar novedades. Test en T7.
- **Saldo de horas por modalidad:** aprovechamiento y participación nunca se mezclan; sobrante se guarda y se consume con el rige del nuevo trámite. Test en T14.
- **Salario global:** persona en global no recibe puntos; puntos que superarían el global se remiten a resolución. Test en T17.
- **Aislamiento entre instituciones:** cada tabla nueva aislada por RLS; un actor de otra institución recibe 404. Test de no-fuga en cada tarea con tabla nueva.

---

## Fase A — Fundaciones (compartidas)

### Task 1: Permisos, ParametrosCarrera y activación del módulo

**Files:**
- Create: `backend/src/Gente360.Dominio/Carrera/ParametrosCarrera.cs`, `.../Carrera/Enums.cs` (`RegimenCarrera { AutoridadPresupuestaria, ServicioCivil, ReglamentoPropio }`, `ModoActivacionCarrera { Inactivo, SoloHistorico, Completo }`)
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<ts>_Inc27CarreraParametros.cs`
- Create: `backend/src/Gente360.Api/Endpoints/CarreraConfiguracionEndpoints.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSet), `backend/src/Gente360.Api/Program.cs` (map endpoints)
- Test: `backend/tests/Gente360.Pruebas/Carrera/ParametrosCarreraTests.cs`

**Interfaces:**
- Produces: `ParametrosCarrera { Id, InstitucionId, Regimen, ModoActivacion, TipoAprobacionId?, DiasAviso (int[]), FechaCorteLey9635 (DateOnly), MesesValidezSalarioReferencia (int) }`; permisos `carrera.ver|gestionar|resolver|configurar`; endpoints `GET/PUT /carrera/parametros`.

- [ ] **Step 1: Write failing test** `ParametrosCarrera_activar_exige_regimen_y_siembra_tabla_para_revision` y `Permisos_carrera_sembrados` (verifica que la migración siembra los 4 permisos y que `PUT /carrera/parametros` con `ModoActivacion=Completo` requiere `Regimen`).
- [ ] **Step 2: Run test, verify FAIL** (`dotnet test --filter ParametrosCarrera`). Esperado: no compila / 404.
- [ ] **Step 3: Implement** la entidad, la migración `Inc27CarreraParametros` (tabla con RLS + `INSERT INTO permiso (recurso, accion) VALUES ('carrera','ver'),('carrera','gestionar'),('carrera','resolver'),('carrera','configurar') ON CONFLICT (recurso, accion) DO NOTHING`), y los endpoints (`GET` con `carrera.ver`/auth, `PUT` con `carrera.configurar`). Default `DiasAviso=[180,90,30]`, `FechaCorteLey9635=2018-12-04`, `MesesValidezSalarioReferencia=6`.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Add no-fuga test** `ParametrosCarrera_aislada_por_institucion` (actor de otra institución → 404) y verificar RLS/policy/GRANT en la tabla.
- [ ] **Step 6: Commit** `feat(carrera): parametros, permisos y activacion del modulo (Inc27CarreraParametros)`.

### Task 2: ReglaCarrera (tabla de puntaje) y ValorPuntoCarrera

**Files:**
- Create: `.../Dominio/Carrera/ReglaCarrera.cs`, `.../Dominio/Carrera/ValorPuntoCarrera.cs`
- Create: `.../Infraestructura/Migraciones/<ts>_Inc27CarreraReglas.cs`
- Create: `.../Api/Endpoints/CarreraReglasEndpoints.cs`
- Test: `.../Pruebas/Carrera/ReglaCarreraTests.cs`, `ValorPuntoCarreraTests.cs`

**Interfaces:**
- Consumes: `ParametrosCarrera` (T1).
- Produces: `ReglaCarrera { Id, InstitucionId, Regimen, TipoAtestado (string: modalidad de curso o nivel de grado), PuntosPorUnidad?, HorasPorPunto?, MaxPuntosPorActividad?, TopeTotalCapacitacion?, AniosVigencia, Norma, VigenteDesde, VigenteHasta? }`; `ValorPuntoCarrera { Id, InstitucionId, Monto, Resolucion, VigenteDesde, VigenteHasta? }`. Endpoints `GET/POST/PUT /carrera/reglas`, `GET/POST /carrera/valor-punto`. Método `IReglasCarrera.VigenteParaAsync(tipoAtestado, fecha, ct)` y `.ValorPuntoVigenteAsync(fecha, ct)`.

- [ ] **Step 1: Write failing test** `ReglaCarrera_rechaza_vigencias_traslapadas` (dos reglas del mismo tipo con fechas que se traslapan → 409), `ReglaCarrera_exige_norma_y_fecha_inicio`, `ReglaCarrera_tope_total_desactivable` (puede guardarse sin `TopeTotalCapacitacion`), `ValorPunto_nuevo_cierra_anterior_el_dia_previo`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** entidades + migración (RLS; índice de exclusión por `(institucion_id, regimen, tipo_atestado)` sobre rango de fechas, estilo `btree_gist` como Nombramiento) + endpoints (`carrera.configurar`). Al insertar un valor de punto nuevo, cerrar el anterior `VigenteHasta = nuevo.VigenteDesde - 1`.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: No-fuga tests** para ambas tablas.
- [ ] **Step 6: Commit** `feat(carrera): reglas de puntaje y valor del punto versionados (Inc27CarreraReglas)`.

### Task 3: Ajustes a entidades existentes (atestados, jornada, tipo documental)

**Files:**
- Modify: `.../Dominio/Expediente/Atestados/Capacitacion.cs` (bool→enum), `.../Dominio/Catalogos/NivelAcademico.cs` seed, `.../Dominio/Expediente/Atestados/GradoAcademico.cs` (+`OrigenLicenciatura`)
- Create: `.../Dominio/Catalogos/Jornada.cs` (catálogo por institución), `.../Dominio/Carrera/OrigenFinanciamiento.cs`, `.../Dominio/Expediente/Atestados/OrigenLicenciatura.cs`
- Modify: `.../Dominio/Expediente/Nombramiento.cs` (+`JornadaId?`), `.../Dominio/Plazas/Plaza.cs` (+`JornadaId?`)
- Create: `.../Infraestructura/Expediente/TiposDocumentalesCarrera.cs` (asegura `comprobante-pago`)
- Create: `.../Infraestructura/Migraciones/<ts>_Inc27AjustesAtestados.cs`
- Test: `.../Pruebas/Carrera/AjustesAtestadosTests.cs`

**Interfaces:**
- Produces: `OrigenFinanciamiento { SinDeclarar, Propio, InstitucionPublica, ActividadGratuita }`; `OrigenLicenciatura { DerivaDelBachillerato, Independiente }`; `Jornada { Id, InstitucionId, Nombre, Proporcion (decimal 0-1), Activo }`; `Capacitacion.Financiamiento` (enum); `GradoAcademico.OrigenLicenciatura?`; `NivelAcademico` con "Especialidad"; `TiposDocumentalesCarrera.AsegurarComprobantePagoAsync(db, inst, ct)`.

- [ ] **Step 1: Write failing test** `Financiamiento_false_migra_a_sin_declarar`, `NivelAcademico_incluye_Especialidad_entre_licenciatura_y_maestria`, `Jornada_catalogo_aislado_por_institucion`, `TipoDocumental_comprobante_pago_idempotente`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** enum `OrigenFinanciamiento` (cambiar la columna bool `financiamiento_institucional` → int con `USING` que mapee `true→InstitucionPublica, false→SinDeclarar` en la migración), agregar `OrigenLicenciatura`, sembrar "Especialidad" (orden entre Licenciatura=6 y Maestría=7, re-numerando o usando orden 6.5→reindex), crear catálogo `Jornada` (RLS) + `JornadaId?` en Nombramiento/Plaza, y `TiposDocumentalesCarrera`.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: No-fuga test** para `Jornada`; verificar que los módulos que usan `Capacitacion.Financiamiento` siguen compilando.
- [ ] **Step 6: Commit** `feat(carrera): ajustes a atestados, catalogo de jornada y tipo documental (Inc27AjustesAtestados)`.

---

## Fase B — Entrega 1 (registro y vencimientos)

### Task 4: ReconocimientoCarrera y SaldoHorasCarrera

**Files:**
- Create: `.../Dominio/Carrera/ReconocimientoCarrera.cs`, `.../Dominio/Carrera/SaldoHorasCarrera.cs`, enums (`OrigenReconocimiento { Local, Migrado, OtraInstitucion }`, `EstadoReconocimiento { Vigente, Historico, Anulado }`, `CausaCierre { Vencimiento, TituloRequisito, PerdidaAfinidad, SalarioGlobal, FinRelacion, Anulacion }`, `ModalidadCurso { Aprovechamiento, Participacion }`)
- Create: `.../Infraestructura/Carrera/ReconocimientoRepositorio.cs` + `IReconocimientoRepositorio`
- Create: `.../Infraestructura/Migraciones/<ts>_Inc27Reconocimiento.cs`
- Test: `.../Pruebas/Carrera/ReconocimientoCarreraTests.cs`

**Interfaces:**
- Consumes: `ReglaCarrera`, `ValorPuntoCarrera` (T2).
- Produces: `ReconocimientoCarrera { Id, InstitucionId, SolicitudId?, PersonaId, AtestadoTipo?, AtestadoId?, Origen, ReferenciaAtestadoExterno?, Puntos, Rige (DateOnly), UltimoDiaPago? (DateOnly), SinVencimiento (bool), ReglaAplicadaId, ValorPuntoSnapshot (decimal), Estado, CausaCierre?, NormaSustento?, DocumentoSustentoId? }`; `SaldoHorasCarrera { Id, InstitucionId, PersonaId, Modalidad, HorasRecibidas, HorasUsadas, HorasDisponibles, HorasPerdidas, CursoOrigenId? }`.

- [ ] **Step 1: Write failing test** `Reconocimiento_unico_por_atestado_local` (índice único parcial `WHERE origen='Local'`: segundo aprobado del mismo atestado → viola), `Reconocimiento_sin_vencimiento_exige_norma_y_documento`, `Reconocimiento_migrado_sin_atestado_local_permitido`, `Reconocimiento_es_agregado_con_estado` (GRANT permite UPDATE del estado pero el repo no reescribe puntos/rige).
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** entidades + migración (RLS; `GRANT SELECT, INSERT, UPDATE`; índice único parcial `(institucion_id, atestado_tipo, atestado_id) WHERE origen = 'Local'`; CHECK `sin_vencimiento → norma_sustento IS NOT NULL AND documento_sustento_id IS NOT NULL`) + repositorio.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: No-fuga tests** para ambas tablas.
- [ ] **Step 6: Commit** `feat(carrera): reconocimiento y saldo de horas (Inc27Reconocimiento)`.

### Task 5: Motor de fechas (rige y vencimiento)

**Files:**
- Create: `.../Dominio/Carrera/CalculadoraFechasCarrera.cs` (servicio puro, sin I/O)
- Test: `.../Pruebas/Carrera/CalculadoraFechasCarreraTests.cs`

**Interfaces:**
- Produces: `CalculadoraFechasCarrera.RigeIngreso(DateOnly recibo) : DateOnly`; `.RigeAjuste(DateOnly recibo) : DateOnly`; `.UltimoDiaPago(DateOnly rige, int aniosVigencia) : DateOnly`.

- [ ] **Step 1: Write failing test** con los ejemplos de la spec: `RigeIngreso(2027-02-10) == 2027-03-01`; `RigeAjuste(2027-06-30) == 2027-07-01`; `RigeAjuste(2027-07-01) == 2028-01-01`; `UltimoDiaPago(2027-07-01, 5) == 2032-06-30`; `UltimoDiaPago(2022-01-01, 5) == 2026-12-31`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** la calculadora (ingreso → primer día del mes siguiente; ajuste ene-jun → 1-jul del mismo año, jul-dic → 1-ene del siguiente; último día = rige + años − 1 día).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): calculadora de rige y vencimiento`.

### Task 6: Migración de puntos existentes (desde campos + CSV)

**Files:**
- Create: `.../Infraestructura/Carrera/ImportadorPuntosCarrera.cs` (reusa el patrón de `ImportadorRelacionPuestos`), `.../Infraestructura/Carrera/SembradorReconocimientosExistentes.cs`
- Create: `.../Api/Endpoints/CarreraMigracionEndpoints.cs`
- Test: `.../Pruebas/Carrera/ImportadorPuntosCarreraTests.cs`

**Interfaces:**
- Consumes: `ReconocimientoCarrera` (T4), campos `FechaReconocimiento`/`FechaVencimiento` de `Capacitacion`/`GradoAcademico`.
- Produces: `POST /carrera/migracion/validar` (dry-run, reporte por fila) y `POST /carrera/migracion/aplicar`; records `ErrorImportacion(fila, mensaje)` / `ResultadoImportacion`.

- [ ] **Step 1: Write failing test** `Migracion_valida_lista_errores_por_fila_sin_guardar`, `Migracion_registro_sin_resolucion_o_rige_queda_por_validar_sin_novedad`, `Migracion_posterior_ley9635_y_mas_de_5_anios_entra_al_historico_y_alerta_si_planilla_paga`, `Migracion_siembra_desde_campos_existentes` (toma `FechaReconocimiento`/`FechaVencimiento` de atestados verificados), `Migracion_guarda_anti_inyeccion_csv`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** el sembrador desde campos + el importador CSV (encabezados normalizados, try/catch por fila con `ChangeTracker.Clear()`, guarda anti-inyección, idempotencia) + endpoints (`carrera.gestionar`). Concilia el total de puntos contra el archivo de planilla (HU-CAR-29).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): migracion de puntos existentes y por CSV`.

### Task 7: NovedadCarrera y cierre diario de vencimientos

**Files:**
- Create: `.../Dominio/Carrera/NovedadCarrera.cs` + enums (`TipoNovedad { Alta, Baja, Cambio }`, `EstadoEntrega { Pendiente, Entregada }`)
- Create: `.../Infraestructura/Carrera/CierreVencimientosCarrera.cs` (servicio invocado por el worker)
- Create: `.../Infraestructura/Migraciones/<ts>_Inc27Novedad.cs`
- Modify: `.../Api/Notificaciones/NotificacionesWorker.cs` (invocar el cierre en el pase diario) o nuevo `BackgroundService`
- Test: `.../Pruebas/Carrera/CierreVencimientosTests.cs`

**Interfaces:**
- Consumes: `ReconocimientoCarrera` (T4), `CalculadoraFechasCarrera` (T5).
- Produces: `NovedadCarrera { Id, InstitucionId, PersonaId, ReconocimientoId?, Tipo, Puntos, Valor, Proporcion, FechaEfectiva, EstadoEntrega, FechaEntrega? }`; `ICierreVencimientosCarrera.EjecutarAsync(inst, hoy, ct) : ResumenCierre`.

- [ ] **Step 1: Write failing test** `Cierre_mueve_a_historico_el_dia_siguiente_al_ultimo_pago_y_genera_baja`, `Cierre_idempotente_no_duplica_si_no_corrio_un_dia`, `Cierre_conserva_puntos_fechas_norma_resolucion_documentos`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** `NovedadCarrera` + migración (RLS, `SELECT/INSERT/UPDATE`) + el servicio de cierre (idempotente: busca `Vigente` con `UltimoDiaPago < hoy`, pasa a `Historico` con `CausaCierre=Vencimiento`, crea `NovedadCarrera` Baja) y engancharlo al pase diario del worker por institución (scope+tenant).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: No-fuga test** para `NovedadCarrera`.
- [ ] **Step 6: Commit** `feat(carrera): novedades y cierre diario de vencimientos (Inc27Novedad)`.

### Task 8: Avisos de vencimiento (180/90/30)

**Files:**
- Create: `.../Infraestructura/Notificaciones/GeneradorVencimientosCarrera.cs` (implementa `IGeneradorNotificaciones`)
- Modify: registro del generador y, si el curso tiene puntos de carrera, suprimir el aviso de vencimiento de capacitación en `GeneradorVencimientos.cs` para no duplicar
- Test: `.../Pruebas/Carrera/AvisosVencimientoCarreraTests.cs`

**Interfaces:**
- Consumes: `ReconocimientoCarrera` (T4), `ParametrosCarrera.DiasAviso` (T1).
- Produces: avisos dedup por banda `venc-carrera:<reconocimientoId>:<umbral>:<uid>` a 180/90/30 días.

- [ ] **Step 1: Write failing test** `Aviso_un_solo_mensaje_por_umbral`, `Aviso_muestra_atestado_puntos_fecha_y_monto_mensual`, `Aviso_capacitacion_con_puntos_se_sustituye_por_el_de_carrera`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** el generador (umbrales desde `ParametrosCarrera.DiasAviso`, dedup por banda como `GeneradorVencimientos`) + la supresión del aviso duplicado de capacitación.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): avisos de vencimiento 180/90/30`.

### Task 9: Export de novedades a planilla y conciliación

**Files:**
- Create: `.../Infraestructura/Carrera/ExportadorNovedadesCarrera.cs`, `.../Api/Endpoints/CarreraNovedadesEndpoints.cs`
- Test: `.../Pruebas/Carrera/ExportadorNovedadesTests.cs`

**Interfaces:**
- Consumes: `NovedadCarrera` (T7).
- Produces: `GET /carrera/novedades/export?periodo=` (CSV: persona/cédula, puntos, valor, proporción, monto, fecha efectiva, tipo), `POST /carrera/novedades/conciliar` (carga puntos pagados, lista diferencias). Marca `EstadoEntrega=Entregada` al exportar.

- [ ] **Step 1: Write failing test** `Export_devuelve_csv_con_columnas_definidas_por_gente360`, `Export_no_repite_entregadas_salvo_que_se_solicite`, `Export_alta_posterior_al_rige_indica_retroactivo`, `Conciliacion_lista_diferencias_por_persona`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** el exportador (columnas Gente 360) + conciliación (reusa el lector CSV). `carrera.gestionar`.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): export de novedades y conciliacion con planilla`.

### Task 10: "Sin vencimiento" (pre-Ley 9635) y reconocimiento único

**Files:**
- Modify: `.../Api/Endpoints/CarreraMigracionEndpoints.cs` o nuevo `CarreraReconocimientosEndpoints.cs`
- Test: `.../Pruebas/Carrera/SinVencimientoTests.cs`

**Interfaces:**
- Consumes: `ReconocimientoCarrera` (T4), `ParametrosCarrera.FechaCorteLey9635` (T1).
- Produces: `POST /carrera/reconocimientos/{id}/marcar-sin-vencimiento` (exige resolución + constancia de continuidad), detección de interrupción → "en revisión".

- [ ] **Step 1: Write failing test** `Marcar_sin_vencimiento_exige_resolucion_y_continuidad`, `Interrupcion_local_deja_la_marca_en_revision`, `No_se_puede_marcar_sin_vencimiento_un_reconocimiento_posterior_al_corte`, `Atestado_ya_reconocido_rechaza_nueva_solicitud_y_enlaza_original`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** el marcado (válido solo si `Rige < FechaCorteLey9635`; detección de huecos locales de nombramiento/cese → `EnRevision`; continuidad entre instituciones = marca manual con documento) y el rechazo por reconocimiento único con enlace al original.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): sin vencimiento pre-9635 y reconocimiento unico`.

### Task 11: Bitácora antes/después y auditoría

**Files:**
- Modify: `.../Dominio/Seguridad/IBitacoraServicio.cs`, `.../Infraestructura/Seguridad/BitacoraServicio.cs` (sobrecarga con `valorNuevo`)
- Test: `.../Pruebas/Carrera/AuditoriaCarreraTests.cs`

**Interfaces:**
- Produces: `IBitacoraServicio.Registrar(accion, entidad, entidadId, valorAnterior, valorNuevo, ct)` (sobrecarga; la firma existente sigue válida).

- [ ] **Step 1: Write failing test** `Bitacora_guarda_valor_anterior_y_nuevo`, `Accion_de_carrera_fuera_de_alcance_devuelve_no_encontrado`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** la sobrecarga de `Registrar` (llena `valor_anterior` y `valor_nuevo`) y usarla en las acciones de carrera resueltas hasta aquí.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): bitacora con valor anterior y nuevo`.

### Task 12: Frontend Entrega 1 (consulta, configuración, migración, reportes)

**Files:**
- Create: `frontend/src/app/features/carrera/` (service `carrera.service.ts`, `mi-carrera.component.*`, `carrera-config.component.*`, `carrera-migracion.component.*`, `carrera-reportes.component.*`)
- Modify: `frontend/src/app/app.routes.ts` (lazy, guards por permiso), `frontend/src/app/.../shell.ts` (menú + gating por `ModoActivacion`)
- Test: specs Vitest por componente

**Interfaces:**
- Consumes: endpoints de T1-T11.

- [ ] **Step 1: Write failing specs** `mi_carrera_muestra_puntos_vigentes_monto_proximo_vencimiento_y_saldo_horas`, `menu_oculto_si_modulo_inactivo`, `config_exige_regimen_al_activar`, `reporte_vigencia_a_fecha_de_corte`.
- [ ] **Step 2: Run specs, verify FAIL.**
- [ ] **Step 3: Implement** pestaña "Carrera profesional" en Mi expediente (puntos vigentes, monto de referencia, próximo vencimiento, saldo de horas, línea de tiempo), pantallas de configuración (parámetros, reglas, valor del punto), migración (CSV con reporte por fila) y reportes (vigencia a fecha, vencimientos por mes/unidad/tipo con monto). Gating de menú por `ModoActivacion`/permiso. Binding de signals (sin `[(ngModel)]`), sin acentos literales en `.ts`.
- [ ] **Step 4: Run specs, verify PASS; `npm run build`.**
- [ ] **Step 5: Commit** `feat(carrera): frontend de consulta, configuracion, migracion y reportes`.

---

## Fase C — Entrega 2 (trámite completo)

### Task 13: SolicitudCarrera y creación de solicitud

**Files:**
- Create: `.../Dominio/Carrera/SolicitudCarrera.cs` + enums (`TipoSolicitud { Ingreso, Ajuste, Traslado }`, `EstadoSolicitud { Borrador, Recibida, EnEstudio, Devuelta, Resuelta, Denegada }`)
- Create: `.../Infraestructura/Migraciones/<ts>_Inc27Solicitud.cs`, `.../Api/Endpoints/CarreraSolicitudesEndpoints.cs`
- Test: `.../Pruebas/Carrera/SolicitudCarreraTests.cs`

**Interfaces:**
- Consumes: `ReconocimientoCarrera` (T4), atestados verificados.
- Produces: `SolicitudCarrera { Id, InstitucionId, PersonaId, Tipo, FechaRecibo, Estado, ResponsableEstudioId?, ResolutorId?, FirmaId?, DocumentoResolucionId?, FechaResolucion? }`; `POST /carrera/solicitudes` (desde Mi expediente), `GET /carrera/solicitudes/bandeja`.

- [ ] **Step 1: Write failing test** `Solicitud_solo_atestados_verificados_sin_reconocimiento_previo`, `Solicitud_devuelve_numero_fecha_hora_recibo_y_rige_estimado`, `Solicitud_bandeja_acotada_por_poblacion`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** entidad + migración (RLS) + endpoints (crear acotado a lo propio; bandeja con `carrera.gestionar`+alcance). Fija `FechaRecibo` = ahora (hora CR).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: No-fuga test** para `SolicitudCarrera`.
- [ ] **Step 6: Commit** `feat(carrera): solicitud de reconocimiento (Inc27Solicitud)`.

### Task 14: Motor de puntos — cursos y saldo de horas

**Files:**
- Create: `.../Dominio/Carrera/CalculadoraPuntosCursos.cs`
- Test: `.../Pruebas/Carrera/CalculadoraPuntosCursosTests.cs`

**Interfaces:**
- Consumes: `ReglaCarrera` (T2), `SaldoHorasCarrera` (T4).
- Produces: `CalculadoraPuntosCursos.Calcular(modalidad, horas, saldoPrevio, regla) : ResultadoPuntos { Puntos, HorasUsadas, HorasSobrantes }`.

- [ ] **Step 1: Write failing test** (ejemplos de la spec): aprovechamiento 130h → 3 pts + 10h; participación 100h → 1 pt + 20h; saldo aprov 10h + curso 30h → 1 pt; modalidades distintas nunca se mezclan; curso > 5 pts → otorga 5 y trata el sobrante según régimen (tope on/off).
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** la calculadora pura (acumula sobrante por modalidad; aplica máx. 5 por actividad; respeta `TopeTotalCapacitacion` si está activo).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): calculo de puntos de cursos con saldo de horas`.

### Task 15: Motor de puntos — grados

**Files:**
- Create: `.../Dominio/Carrera/CalculadoraPuntosGrados.cs`
- Test: `.../Pruebas/Carrera/CalculadoraPuntosGradosTests.cs`

**Interfaces:**
- Consumes: `ReglaCarrera` (T2), `NivelAcademico`/`GradoAcademico.OrigenLicenciatura` (T3).
- Produces: `CalculadoraPuntosGrados.Calcular(nivel, origenLicenciatura?, esRequisitoDelPuesto, regla) : ResultadoPuntos`.

- [ ] **Step 1: Write failing test** título requisito → 0 con causa; maestría adicional → 10; licenciatura derivada → 5, independiente → 8; especialidad → 7; doctorado → 12; bachillerato → 3; varios grados conservan su propio plazo (se materializa en T16/T19).
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** la calculadora pura por nivel + origen.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): calculo de puntos de grados`.

### Task 16: Estudio y validación de requisitos

**Files:**
- Create: `.../Dominio/Carrera/EvaluadorRequisitos.cs`, `.../Api/Endpoints/CarreraEstudioEndpoints.cs`
- Test: `.../Pruebas/Carrera/EvaluadorRequisitosTests.cs`

**Interfaces:**
- Consumes: Manual de Puestos (`DescripcionPuesto` vigente de la clase), `Nombramiento`/`Jornada`, `EvaluacionAnual` (T17), `SalarioReferencia` (T17), calculadoras (T14/T15).
- Produces: `GET /carrera/solicitudes/{id}/estudio` (semáforo cumple/no cumple/por revisar por cada requisito), `POST .../calcular`.

- [ ] **Step 1: Write failing test** `Estudio_muestra_semaforo_por_requisito` (esquema salarial, puesto, jornada, evaluación, título requisito, financiamiento, fecha del curso, reconocimiento único), `Requisito_legal_incumplido_impide_aprobar`, `Afinidad_exige_fundamento_escrito`, `Clase_con_manual_vigente_compara_atestados_con_requisitos`, `Clase_sin_manual_pide_requisito_a_mano`, `Experiencia_aporta_cero_y_muestra_la_norma`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** el evaluador (lee requisitos del Manual vigente vía `ItemDescripcionPuesto` + `CatalogoGradoAcademicoId`; excluye lo que es requisito; experiencia = 0) + endpoints (`carrera.gestionar`+alcance).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): estudio y validacion de requisitos`.

### Task 17: Evaluación anual, salario de referencia y control de salario global

**Files:**
- Create: `.../Dominio/Carrera/EvaluacionAnual.cs`, `.../Dominio/Carrera/SalarioReferencia.cs`, `.../Infraestructura/Carrera/ControlSalarioGlobal.cs`
- Create: `.../Infraestructura/Migraciones/<ts>_Inc27EvaluacionSalario.cs`, endpoints de carga CSV
- Test: `.../Pruebas/Carrera/ControlSalarioGlobalTests.cs`, `EvaluacionAnualTests.cs`

**Interfaces:**
- Produces: `EvaluacionAnual { Id, InstitucionId, PersonaId, Anio, Calificacion, Fuente, JustificacionExcepcion?, DocumentoId? }`; `SalarioReferencia { Id, InstitucionId, PersonaId, SalarioCompuestoTotal, FechaCorte, Fuente }`; `IControlSalarioGlobal.Evaluar(persona, puntosNuevos, categoria, salarioRef) : ResultadoGlobal`.

- [ ] **Step 1: Write failing test** `Evaluacion_csv_informa_errores_por_fila`, `Calificacion_inferior_a_muy_bueno_impide_ajuste_el_ano_siguiente`, `Global_no_recibe_puntos`, `Compuesto_mayor_al_global_bloquea_nuevos`, `Puntos_que_superan_el_global_remiten_a_resolucion`, `Salario_referencia_con_mas_de_seis_meses_pide_actualizar`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** entidades + migración (RLS) + carga CSV (reusa importador) + `ControlSalarioGlobal` (usa `CategoriaSalarial.Tipo`/`MontoGlobal` y `SalarioReferencia`).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: No-fuga tests** para ambas tablas.
- [ ] **Step 6: Commit** `feat(carrera): evaluacion anual, salario de referencia y control de global (Inc27EvaluacionSalario)`.

### Task 18: Devolución y correcciones

**Files:**
- Modify: `.../Api/Endpoints/CarreraEstudioEndpoints.cs`
- Test: `.../Pruebas/Carrera/DevolucionTests.cs`

**Interfaces:**
- Produces: `POST /carrera/solicitudes/{id}/devolver` (detalle + plazo; notifica), conserva `FechaRecibo` original si la configuración lo permite.

- [ ] **Step 1: Write failing test** `Devolver_envia_detalle_y_plazo_por_correo_y_app`, `Respuesta_dentro_de_plazo_conserva_fecha_recibo_original_si_config`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** la devolución (estado `Devuelta`, motivo obligatorio, notificación) y el reenvío que conserva recibo.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): devolucion de solicitudes con detalle y plazo`.

### Task 19: Resolver y firmar

**Files:**
- Modify: `.../Dominio/Firma/EnumsFirma.cs` (+`ResolucionCarrera`), create `.../Infraestructura/Firma/CierreResolucionCarrera.cs` (`ICierreFirma`)
- Create: `.../Infraestructura/Carrera/GeneradorResolucionCarreraPdf.cs`, `.../Api/Endpoints/CarreraResolucionEndpoints.cs`
- Test: `.../Pruebas/Carrera/ResolucionCarreraTests.cs`

**Interfaces:**
- Consumes: `SolicitudCarrera` (T13), step-up (`IVerificadorStepUp`), `IClienteRubrica`, calculadoras.
- Produces: `POST /carrera/solicitudes/{id}/resolver` (aprobar con `metodo=stepup|firma`), `POST .../denegar`; materializa `ReconocimientoCarrera` por atestado al aprobar (cada grado su propio rige); PDF con atestado/puntos/norma/rige/último día.

- [ ] **Step 1: Write failing test** `Aprobar_pide_stepup_o_firma_segun_institucion`, `Pdf_detalla_atestado_puntos_norma_rige_ultimo_dia`, `Denegar_exige_motivo_e_informa_plazo_de_recurso`, `No_puede_resolver_el_propio_caso_ni_el_que_estudio` (403), `Aprobar_crea_novedad_alta`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** `TipoFirma.ResolucionCarrera` + `CierreResolucionCarrera` (callback materializa reconocimientos + novedades Alta, consolidación atómica), rama step-up/firma como en el Manual de Puestos, PDF QuestPDF, SoD (403 si actor == estudió o == persona).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): resolver y firmar con RUBRICA/step-up`.

### Task 20: Revisión por movimientos de personal

**Files:**
- Modify: `.../Infraestructura/AccionesPersonal/SolicitudAccionPersonalRepositorio.cs` (hook tras `AplicarAsync`), `.../Infraestructura/Expediente/...Cese...` (hook tras `CesarAsync`)
- Create: `.../Infraestructura/Carrera/RevisionPorMovimiento.cs`
- Test: `.../Pruebas/Carrera/RevisionPorMovimientoTests.cs`

**Interfaces:**
- Consumes: `ReconocimientoCarrera` (T4), Manual de Puestos (requisitos de la nueva clase).
- Produces: `RevisionPorMovimiento.ProcesarAsync(movimiento, ct)` — crea tarea con atestados afectados; cierra desde el rige del movimiento el título que ahora es requisito; novedad de cambio por nueva proporción; cese cierra todo.

- [ ] **Step 1: Write failing test** `Ascenso_crea_tarea_con_atestados_afectados`, `Titulo_que_ahora_es_requisito_se_cierra_desde_el_rige_del_movimiento`, `Cambio_de_jornada_genera_novedad_con_nueva_proporcion`, `Jornada_inferior_a_medio_tiempo_pide_resolver_continuidad`, `Cese_cierra_todos_los_reconocimientos`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** el enganche en `AplicarAsync`/`CesarAsync` + el servicio de revisión (compara nueva clase vs atestados reconocidos; cierre con `CausaCierre=TituloRequisito`; novedad Cambio por proporción).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): revision de puntos por movimientos de personal`.

### Task 21: Configuración de cadena de aprobación y avisos

**Files:**
- Modify: `.../Api/Endpoints/CarreraConfiguracionEndpoints.cs`
- Test: `.../Pruebas/Carrera/ConfiguracionAprobacionTests.cs`

**Interfaces:**
- Consumes: tipos de aprobación de Acciones de Personal.
- Produces: `PUT /carrera/parametros` ampliado (tipo de aprobación reutilizado, `DiasAviso`); una solicitud en trámite conserva la cadena original.

- [ ] **Step 1: Write failing test** `Config_reutiliza_tipos_de_aprobacion_existentes`, `Avisos_por_defecto_180_90_30`, `Solicitud_en_tramite_conserva_la_cadena_original`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** la configuración (selección de `TipoAprobacionId` existente; `DiasAviso` editable) y el congelado de la cadena por solicitud.
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): configuracion de aprobacion y avisos`.

### Task 22: Frontend Entrega 2 (solicitud, estudio, resolución)

**Files:**
- Create: `frontend/src/app/features/carrera/solicitud-carrera.component.*`, `estudio-carrera.component.*`, `resolucion-carrera.component.*`, `evaluacion-anual.component.*`, `salario-referencia.component.*`
- Test: specs Vitest

**Interfaces:**
- Consumes: endpoints de T13-T21.

- [ ] **Step 1: Write failing specs** `solicitud_elige_atestados_verificados_sin_reconocimiento`, `solicitud_avisa_fecha_limite_si_faltan_15_dias`, `estudio_muestra_semaforo`, `resolucion_pide_stepup_o_firma`, `evaluacion_carga_csv_con_errores`.
- [ ] **Step 2: Run specs, verify FAIL.**
- [ ] **Step 3: Implement** las pantallas (solicitud desde Mi expediente con aviso de fecha límite; estudio con semáforo + fundamento de afinidad; resolución con step-up/firma + PDF; carga de evaluación anual y salario de referencia). Signals, sin acentos literales.
- [ ] **Step 4: Run specs, verify PASS; `npm run build`.**
- [ ] **Step 5: Commit** `feat(carrera): frontend de solicitud, estudio y resolucion`.

---

## Fase D — Entrega 3 (servicios adicionales)

### Task 23: Recursos (impugnación)

**Files:**
- Create: `.../Dominio/Carrera/RecursoCarrera.cs`, `.../Infraestructura/Migraciones/<ts>_Inc27Recurso.cs`, `.../Api/Endpoints/CarreraRecursosEndpoints.cs`
- Test: `.../Pruebas/Carrera/RecursoCarreraTests.cs`

**Interfaces:**
- Consumes: `SolicitudCarrera` (T13, el blanco del recurso), calendario hábil de vacaciones.
- Produces: `RecursoCarrera { Id, InstitucionId, SolicitudId, Tipo, Fecha, Plazo, Resultado?, Extemporaneo }`; `POST /carrera/solicitudes/{id}/recurso`, resolución del recurso.

- [ ] **Step 1: Write failing test** `Recurso_posterior_a_3_dias_habiles_es_extemporaneo`, `Computo_de_plazo_usa_calendario_habil_con_feriados`, `Recurso_acogido_genera_reconocimiento_con_el_rige_de_la_resolucion`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** entidad + migración (RLS) + endpoints (plazo hábil reutilizando el calendario de vacaciones).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: No-fuga test** para `RecursoCarrera`.
- [ ] **Step 6: Commit** `feat(carrera): recursos de impugnacion (Inc27Recurso)`.

### Task 24: Simulador de puntos

**Files:**
- Create: `.../Api/Endpoints/CarreraSimuladorEndpoints.cs`
- Test: `.../Pruebas/Carrera/SimuladorTests.cs`

**Interfaces:**
- Consumes: calculadoras (T14/T15), `CalculadoraFechasCarrera` (T5).
- Produces: `POST /carrera/simular` (no persiste; devuelve puntos/saldo/rige/vencimiento estimados + aviso de que no es reconocimiento).

- [ ] **Step 1: Write failing test** `Simular_muestra_puntos_saldo_rige_y_vencimiento`, `Simular_aclara_que_no_es_reconocimiento`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** el simulador (reusa calculadoras; sin persistir; `carrera.ver`/propio).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): simulador de puntos`.

### Task 25: Constancia de puntos verificable

**Files:**
- Modify: `.../Dominio/Constancias/Enums.cs` (+`CarreraProfesional`), create generador + endpoint
- Test: `.../Pruebas/Carrera/ConstanciaCarreraTests.cs`

**Interfaces:**
- Consumes: `ConstanciaEmitida`/`VerificacionConstancia` existentes, `ReconocimientoCarrera` (T4), `ParametrosCarrera.FechaCorteLey9635`.
- Produces: emisión de constancia de carrera (separa puntos pre/post Ley 9635 con fechas); verificación pública sin montos.

- [ ] **Step 1: Write failing test** `Constancia_separa_puntos_pre_y_post_ley9635_con_fechas`, `Verificacion_publica_confirma_validez_sin_mostrar_montos`.
- [ ] **Step 2: Run test, verify FAIL.**
- [ ] **Step 3: Implement** `TipoConstancia.CarreraProfesional` + generador (snapshot) + verificación pública (reusa `GET /publico/constancias/{codigo}`).
- [ ] **Step 4: Run test, verify PASS.**
- [ ] **Step 5: Commit** `feat(carrera): constancia de puntos verificable`.

### Task 26: Frontend Entrega 3 (recursos, simulador, constancia)

**Files:**
- Create: `frontend/src/app/features/carrera/recurso-carrera.component.*`, `simulador-carrera.component.*`, `constancia-carrera.component.*`
- Test: specs Vitest

**Interfaces:**
- Consumes: endpoints de T23-T25.

- [ ] **Step 1: Write failing specs** `recurso_en_linea_dentro_de_plazo`, `simulador_muestra_estimado_y_aclaracion`, `constancia_separa_pre_y_post_9635`.
- [ ] **Step 2: Run specs, verify FAIL.**
- [ ] **Step 3: Implement** las pantallas (recurso en línea, simulador, constancia). Signals, sin acentos literales.
- [ ] **Step 4: Run specs, verify PASS; `npm run build`.**
- [ ] **Step 5: Commit** `feat(carrera): frontend de recursos, simulador y constancia`.

---

## Notas de ejecución

- **Orden:** Fase A → B → C → D. Dentro de cada fase, las tareas de backend antes que su frontend. Las calculadoras puras (T5, T14, T15) no dependen de BD y pueden adelantarse.
- **Despliegue (post-merge):** aplicar las migraciones `Inc27*` a QA (`gente360-pg-qa` :5433) y prod (`gente360-pg-prod` :5434) con `dotnet ef migrations script --idempotent` (project+startup = Gente360.Infraestructura, compilado) canalizado por `docker exec -i ... psql -v ON_ERROR_STOP=1`. Verificar RLS/policy/GRANT en cada tabla nueva. Grants de permisos `carrera.*` a roles reales = config de negocio (QA demo sí; prod CRINNOVASOFT no fabricar). Cargar reglas/valor del punto (Decreto 42945-H) como datos por institución.
- **Config de negocio pendiente (RH/Legal):** las "Decisiones por validar" del diseño (§14) se cargan como datos; obtener los lineamientos MIDEPLAN 2026 antes de usar la Entrega 2 en producción.
