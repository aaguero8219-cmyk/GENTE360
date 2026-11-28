# Gente 360 — Incremento 1 · Plan de implementación del FRONTEND (Angular)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Entregar la aplicación Angular 22 de la columna vertebral de Gente 360 — ingreso con MFA, cascarón responsivo y parametrizable del sistema de diseño de los prototipos, y las pantallas del expediente (personas, Expediente 360, registrar atestado, nombramientos/cese, documentos, parametrización, seguridad y un tablero mínimo) — consumiendo la API del Incremento 1 ya construida.

**Architecture:** App Angular 22 standalone + **signals** en `frontend/`, dentro del monorepo `C:\PROYECTO\GENTE360`. Capas: `@core` (servicios singleton: auth, API, interceptores, guard, tema), `@shared` (cascarón/layout, componentes y estilos del sistema de diseño), `@features/*` (una carpeta por área: auth, personas, expediente, parametrizacion, seguridad, dashboard). Router con layout shell + rutas protegidas por guard. HTTP contra la API .NET del Inc 1; el JWT (con claim `institucion_id`) viaja en `Authorization: Bearer` vía interceptor. El sistema de diseño se porta de `C:\PROYECTO\GRH\prototipos-ghe\assets\is.css` a estilos globales; el cascarón (sidebar/topbar/pie) y el panel de parametrización en vivo se reimplementan como componentes Angular.

**Tech Stack:** Angular 22 (standalone, signals, control flow `@if`/`@for`) · TypeScript · SCSS (is.css portado) · HttpClient con interceptores funcionales · pruebas unitarias headless (runner fijado en T1, una sola orden, sin navegador manual) · Prettier/ESLint si el scaffold los trae.

**Spec:** `docs/superpowers/specs/2026-11-28-gente360-fundacion-design.md` (§6.6 Frontend y §2 alcance) y el spec `docs/spec/requerimientos-historias-usuario.md`. Diseño visual y disposición: los prototipos en `C:\PROYECTO\GRH\prototipos-ghe\` (login.html, dashboard.html, personas.html, expediente.html, registrar-grado.html, parametrizacion.html, seguridad.html, assets/is.css, assets/app.js). Contrato de la API: el backend ya mergeado (ver **Contrato de la API** abajo).

## Global Constraints

- **Angular 22:** componentes standalone + **signals**. Usar `@if`/`@for`. **Nunca** `[(ngModel)]`; usar `[ngModel]="x()" (ngModelChange)="x.set($event)"` (signals) o `[ngModel]="x" (ngModelChange)="x = $event"` (propiedades). El binding `as` solo en el `@if` primario.
- **Alias de imports:** `@env/environment`, `@core/...`, `@shared/*` → `src/app/shared`, `@features/*` → `src/app/features`.
- **Encoding:** en **templates en línea** (backticks) y en strings de TS NO usar tildes ni ñ directas; usar entidades Unicode (`\u00f3`, `\u00f1`). En **templates `.html` externos** se pueden usar tildes reales (y entidades HTML `&oacute;`). `.json`/`.md` con tildes reales. Preferir templates `.html` externos para texto con acentos.
- **JWT:** se guarda en `localStorage` con la clave **`g360_token`** (propia de este producto; NO reusar `ifam_grh_token` de SIGESTI). Nunca loguear el token.
- **Multiinstitución:** el `institucion_id` va dentro del JWT; el front NO lo envía aparte. El login resuelve la institución por **`codigoInstitucion`** (slug).
- **Accesibilidad/responsive:** WCAG 2.1 AA; adaptable a escritorio/tableta/teléfono (breakpoints 1024/860/640 como en los prototipos); tareas frecuentes en ≤3 pasos.
- **Identidad visual:** tokens del kit InnovaSoft (marino/azul/violeta, Plus Jakarta Sans), parametrizable por institución (marca) y por usuario (modo/densidad/radio).
- **Commits:** frecuentes, uno por tarea mínimo, en español, `feat(area): ...` / `test(area): ...`.

## Review Focus

Entradas/condiciones que el diseño implica y que conviene pin-ear con pruebas, las más peligrosas primero (cada una con su prueba en la tarea dueña):

1. **Token ausente/expirado o 401 de la API:** el guard redirige a login y el interceptor limpia la sesión; nunca se queda en una pantalla rota ni se filtra el token. → T3.
2. **Login sin `codigoInstitucion` vs con MFA:** sin código, intento de plataforma; con MFA, el login NO entrega JWT hasta el segundo paso (reto → código). La UI maneja el reto y el 401 de credenciales/código. → T3.
3. **Reingreso / identificación duplicada (409) y validaciones (400):** la UI muestra el error del API en lenguaje claro, no un crash. → T4.
4. **Terminología por institución:** las etiquetas ("persona funcionaria"/"colaborador", etc.) salen de `/parametrizacion/terminologia`, no hardcodeadas. → T7 (y consumo donde aplique).
5. **Carga de documento sobredimensionada/!multipart (413/400):** la UI informa el límite, no rompe. → T6.

---

## Contrato de la API (Incremento 1, ya construido)

Base URL configurable en `@env`. JWT Bearer salvo login. Respuestas 401/403/404/409/400 con cuerpo de error.

- **Auth:** `POST /auth/login` `{correo, contrasena, codigoInstitucion?}` → `{requiereMfa:bool, reto?:string, token?:string}`. `POST /auth/mfa` `{reto, codigo}` → `{token}`. JWT claims: `sub`, `institucion_id` (ausente = plataforma), `role` (array).
- **Plataforma:** `POST /plataforma/instituciones` `{nombre, tipo, codigo?, ...}` → `InstitucionDto{id,nombre,tipo,codigo,...}` (409 si codigo duplica, 400 si formato inválido); `GET /plataforma/instituciones`. (Rol admin de plataforma.)
- **Personas:** `GET /personas?q=&estado=&unidadId=&pagina=&tamano=` → página `{items,total,...}`; `POST /personas` (crea o reabre pasivo → 200/201, 409 si activa duplicada); `GET /personas/{id}`.
- **Nombramientos/cese:** `GET /personas/{id}/nombramientos`; `POST /personas/{id}/nombramientos` (409 solape); `GET /personas/{id}/nombramientos/vigente?fecha=`; `POST /personas/{id}/cese` `{motivo,fecha,numeroAccionPersonal}`.
- **Atestados:** `GET /personas/{id}/atestados`; `POST /personas/{id}/atestados/{tipo}` (`grados|certificaciones|capacitaciones|experiencias|idiomas`). Nacen Pendiente; sin verificación en Inc 1.
- **Antigüedad:** `GET /personas/{id}/antiguedad?fecha=` → `{anios,meses,semanas,dias,...}`.
- **Documentos:** `POST /personas/{id}/documentos` (multipart: archivo + metadatos; 413 si supera el límite); `GET /personas/{id}/documentos` (metadatos, sin bytes).
- **Expediente:** `GET /personas/{id}/expediente` → resumen (persona + nombramiento vigente + antigüedad + conteos); `GET /personas/{id}/linea-tiempo` → eventos ordenados.
- **Catálogos:** `GET/POST/PUT/DELETE /catalogos/{unidades|clases-puesto|tipos-documentales}` (escritura: permiso `catalogos.editar`); `GET` de globales `{paises|niveles-academicos|instituciones-educativas}`.
- **Parametrización:** `GET/PUT /parametrizacion/{terminologia|marca|modulos}` (admin de institución).
- **Permisos** relevantes: `personas.ver`, `personas.editar`, `catalogos.editar`, `expediente.ver`, admin de institución/plataforma (bypass).
- **Dependencia a confirmar:** no hay (aún) endpoint de **lectura de bitácora**. La pantalla de Seguridad (T8) lo consume si existe `GET /bitacora` (paginado, por institución); si no, se entrega como "pr\u00f3ximamente" y se anota como prerrequisito de backend (tarea chica aparte). El builder verifica su existencia al empezar T8.

## File Structure

```
frontend/
  src/
    environments/environment.ts              # @env — apiBase, etc.
    styles.scss                              # is.css portado + tokens + temas
    app/
      app.config.ts  app.routes.ts  main.ts
      core/
        api/api.ts                           # base HTTP (apiBase, helpers)
        auth/auth.service.ts  auth.guard.ts  auth.interceptor.ts  sesion.store.ts
        tema/tema.service.ts                 # signals + localStorage (marca/modo/densidad/radio)
      shared/
        layout/shell.ts  shell.html  shell.scss   # sidebar+topbar+pie responsive + panel tema
        ui/                                   # badges, chips, tabs, etc. reutilizables
      features/
        auth/login.ts  mfa.ts
        dashboard/dashboard.ts
        personas/personas-lista.ts  persona-form.ts
        expediente/expediente.ts  (+ paneles: resumen, nombramientos, atestados, documentos, linea-tiempo)
        atestados/atestado-form.ts
        parametrizacion/parametrizacion.ts  catalogos.ts  instituciones.ts
        seguridad/seguridad.ts
```

Un archivo por responsabilidad; componentes de pantalla finos que delegan en servicios de `@core`. Seguir el cascarón y los estilos de los prototipos.

---

### Task 1: Scaffold de la app Angular + arranque

**Files:** Create `frontend/` (Angular 22 standalone), `src/environments/environment.ts`, `src/app/app.config.ts`, `app.routes.ts`, `tsconfig` path aliases; Test: `src/app/app.spec.ts` (smoke).

**Interfaces:**
- Produces: proyecto que compila (`ng build`) y un runner de pruebas **headless de una sola orden** (fijado aquí: Jest vía jest-preset-angular, o el runner Vitest/Karma-headless que el builder deje documentado en README). Aliases `@env/@core/@shared/@features` resueltos. `provideHttpClient(withInterceptors([...]))` y `provideRouter(rutas)` en `app.config.ts`. `environment.apiBase`.

- [ ] **Step 1:** Write a failing smoke test `app.spec.ts` that creates the root component and asserts it renders.
- [ ] **Step 2:** Run the test runner → FAIL (app no existe).
- [ ] **Step 3:** `ng new` (standalone, scss, routing) dentro de `frontend/`; configurar aliases en tsconfig; `environment.ts` con `apiBase`; runner headless; root shell mínimo con `<router-outlet>`.
- [ ] **Step 4:** Run build + test → PASS.
- [ ] **Step 5:** Commit `feat(frontend): scaffold Angular 22 standalone con aliases y runner headless`.

---

### Task 2: Sistema de diseño + cascarón responsivo y parametrizable

**Files:** Create `src/styles.scss` (port de `is.css` + tokens + temas marca/oscuro/radio/densidad), `shared/layout/shell.{ts,html,scss}`, `core/tema/tema.service.ts`; Test: `tema.service.spec.ts`, `shell.spec.ts`.

**Interfaces:**
- Consumes: T1.
- Produces: `ShellComponent` (layout con sidebar+topbar+pie, `<router-outlet>`, cajón off-canvas ≤1024 con velo, migas) usado por las rutas protegidas. `TemaService` (signals `marca`, `modo`, `densidad`, `radio`; persiste en `localStorage` `g360-prefs`; aplica clases al `<body>`; `aplicar()`/`set*`). El panel flotante de tema vive en el shell.

- [ ] **Step 1:** `tema.service.spec.ts`: setear modo "oscuro" aplica la clase al body y persiste en localStorage; `shell.spec.ts`: a ≤1024 el toggle abre el cajón (clase `menu-open`).
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Portar `is.css` a `styles.scss` (incluidos los breakpoints y gotchas ya resueltos: `.main{min-width:0}`, `grid-template-columns:minmax(0,1fr)`, etc.); implementar `ShellComponent` y `TemaService`.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(frontend): sistema de diseno portado y cascaron responsivo con tema en vivo`.

---

### Task 3: Núcleo HTTP + autenticación (login + MFA) + guard + interceptor

**Files:** Create `core/api/api.ts`, `core/auth/sesion.store.ts`, `auth.service.ts`, `auth.interceptor.ts`, `auth.guard.ts`, `features/auth/login.ts`, `mfa.ts`; Test: `auth.service.spec.ts`, `auth.interceptor.spec.ts`, `auth.guard.spec.ts`, `login.spec.ts`.

**Interfaces:**
- Consumes: T1, T2 (login usa `data-shell="off"`, sin cascarón).
- Produces: `SesionStore` (signals `token`, `usuario` derivado del JWT: `sub`, `institucionId`, `roles`; persiste `g360_token`; `entrar(token)`, `salir()`). `AuthService.login(correo,contrasena,codigoInstitucion?) -> {requiereMfa, reto?, token?}` y `confirmarMfa(reto,codigo) -> {token}`. `authInterceptor` (agrega `Authorization: Bearer` si hay token; en 401 llama `salir()` y redirige a `/login`). `authGuard` (sin token → `/login`). Pantallas login (correo+contraseña+código de institución opcional) y MFA (código) con signals.

- [ ] **Step 1:** Tests: `Login_correcto_sin_mfa_guarda_token_y_navega`; `Login_con_mfa_no_guarda_token_hasta_confirmar` (login devuelve `requiereMfa`, navega a MFA, recién ahí guarda); `Interceptor_agrega_bearer_y_en_401_cierra_sesion_y_redirige`; `Guard_sin_token_redirige_a_login`; `Login_credenciales_invalidas_muestra_error` (401 → mensaje claro).
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar store/servicio/interceptor/guard y las dos pantallas. Decodificar el JWT (payload base64) para los claims; no confiar en él para seguridad (la API valida), solo para UI.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(frontend): ingreso local con MFA, interceptor Bearer, guard y manejo de 401`.

---

### Task 4: Personas — directorio + alta/reingreso

**Files:** Create `features/personas/personas-lista.ts` (+ html/scss), `persona-form.ts`, `core/api/personas.api.ts`; Test: `personas-lista.spec.ts`, `persona-form.spec.ts`.

**Interfaces:**
- Consumes: T3 (sesión), la API de personas.
- Produces: `PersonasApi` (listar con `q/estado/unidadId/pagina/tamano`, crear, obtener). Lista con búsqueda (debounced), chips de estado, filtro por unidad, paginación; botón "Nueva persona"; fila → Expediente. Form de alta con validación; maneja **409** (identificación duplicada) y **400** mostrando el mensaje del API.

- [ ] **Step 1:** Tests: `Lista_muestra_personas_y_pagina`; `Busca_por_texto_llama_al_api_con_q`; `Alta_valida_y_crea`; `Alta_duplicada_muestra_el_error_409` (Review Focus #3).
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar API + lista + form (signals; sin `[(ngModel)]`).
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(frontend): directorio de personas y alta con reingreso`.

---

### Task 5: Expediente 360 (vista agregada + pestañas + línea de tiempo)

**Files:** Create `features/expediente/expediente.ts` (+ paneles resumen/nombramientos/atestados/documentos/linea-tiempo), `core/api/expediente.api.ts`; Test: `expediente.spec.ts`.

**Interfaces:**
- Consumes: T3/T4; API expediente, nombramientos, atestados, documentos, línea-tiempo, antigüedad.
- Produces: `ExpedienteApi` (resumen, lineaTiempo, nombramientos, atestados, documentos, antiguedad por personaId). Componente con cabecera (persona + badges estado/condición + antigüedad) y pestañas Resumen 360 / Nombramientos / Atestados / Documentos / Línea de tiempo, replicando `expediente.html`. Cada atestado muestra su estado de verificación; documentos se listan (sin descargar bytes).

- [ ] **Step 1:** Tests: `Expediente_carga_resumen_y_muestra_antiguedad_y_nombramiento_vigente`; `Pestana_atestados_muestra_estado_de_verificacion`; `Linea_tiempo_se_muestra_en_orden`.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar API + componente + paneles.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(frontend): expediente 360 con pestanas y linea de tiempo`.

---

### Task 6: Acciones del expediente — registrar atestado, nombramiento, cese, documento

**Files:** Create `features/atestados/atestado-form.ts`, acciones de nombramiento/cese (en el panel de T5 o componentes propios), carga de documento; `core/api/*` según haga falta; Test: `atestado-form.spec.ts`, `documento-carga.spec.ts`, `cese.spec.ts`.

**Interfaces:**
- Consumes: T5.
- Produces: form de registrar atestado por tipo (campos §6.1 según tipo; validaciones de capacitación: horas>0, fecha fin ≥ inicio) que queda Pendiente; `POST` nombramiento (maneja 409 solape) y `POST` cese (motivo/fecha/acción → persona Pasiva); carga de documento multipart con límite y tipos, mostrando **413/400** en lenguaje claro (Review Focus #5).

- [ ] **Step 1:** Tests: `Registrar_grado_exige_obligatorios_y_queda_pendiente`; `Capacitacion_rechaza_fecha_invalida_en_la_ui`; `Carga_documento_sobredimensionada_muestra_413`; `Cese_pide_motivo_y_marca_pasivo`.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar los forms/acciones.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(frontend): registrar atestado, nombramiento, cese y carga de documentos`.

---

### Task 7: Parametrización + catálogos + alta de institución (plataforma)

**Files:** Create `features/parametrizacion/parametrizacion.ts`, `catalogos.ts`, `instituciones.ts`, `core/api/parametrizacion.api.ts`, `catalogos.api.ts`; Test: `parametrizacion.spec.ts`, `catalogos.spec.ts`, `instituciones.spec.ts`.

**Interfaces:**
- Consumes: T3.
- Produces: pantallas de **terminología/marca/módulos** (GET/PUT, admin de institución) — al guardar marca, el `TemaService` refleja los colores; **catálogos** (unidades jerárquicas con árbol, clases de puesto, tipos documentales) con permiso `catalogos.editar`; y **alta/listado de instituciones** para admin de plataforma (con `codigo`). `ParametrizacionApi`, `CatalogosApi`.

- [ ] **Step 1:** Tests: `Guarda_terminologia_y_marca`; `Catalogo_sin_permiso_oculta_edicion`; `Alta_institucion_muestra_codigo_generado`.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar APIs + pantallas; la terminología alimenta las etiquetas (Review Focus #4).
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(frontend): parametrizacion, catalogos y alta de institucion`.

---

### Task 8: Tablero mínimo + Seguridad (bitácora) + "próximamente"

**Files:** Create `features/dashboard/dashboard.ts`, `features/seguridad/seguridad.ts`, rutas/enlaces del menú; Test: `dashboard.spec.ts`, `seguridad.spec.ts`.

**Interfaces:**
- Consumes: T3–T7.
- Produces: tablero con contadores reales (p. ej. personas activas/pasivas, atestados pendientes) a partir de los endpoints existentes; pantalla de **Seguridad** que lista la **bitácora** (solo lectura) **si existe** `GET /bitacora` — el builder verifica al empezar; si no existe, la deja como "pr\u00f3ximamente" y anota el prerrequisito de backend. Los módulos fuera de Inc 1 (vacaciones, verificación, autoservicio, flujos, IA, reportes) aparecen en el menú deshabilitados/"pr\u00f3ximamente".

- [ ] **Step 1:** Tests: `Dashboard_muestra_contadores_reales`; `Seguridad_lista_bitacora_o_muestra_proximamente` (según el endpoint); `Menu_marca_modulos_fuera_de_alcance_como_proximamente`.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(frontend): tablero minimo, bitacora de seguridad y modulos proximamente`.

---

### Task 9: Verificación en navegador (build + humo) y pulido responsivo/accesibilidad

**Files:** ninguno nuevo obligatorio; ajustes menores + `README` de ejecución.

**Interfaces:** Consumes: todo.

- [ ] **Step 1:** `ng build` de producción sin errores; levantar la app contra la API (seed `ifam` + admin) y verificar en el navegador (herramientas de preview) el flujo: login → dashboard → personas → expediente → registrar atestado; revisar consola sin errores, 375/768/1440 y modo oscuro.
- [ ] **Step 2:** Corregir lo que aparezca (overflow, contraste, foco/teclado, etiquetas).
- [ ] **Step 3:** Correr la suite completa de pruebas → PASS; documentar en README cómo correr front + API.
- [ ] **Step 4:** Commit `chore(frontend): verificacion en navegador y pulido responsivo/accesibilidad`.

---

## Notas de ejecución

- La `apiBase` de desarrollo apunta al backend local (Kestrel). CORS: si el backend aún no habilita el origen del front, es un ajuste chico de backend (anotar como prerrequisito al integrar).
- El backend se levanta con su Postgres (Docker/Testcontainers no aplica aquí; usar un Postgres de dev + `dotnet run` con la cadena en user-secrets + `--sembrar` una vez para tener `ifam` y el admin).
- Orden: T1→T2→T3 (base) → T4→T5→T6 (expediente) → T7, T8 → T9 al final. T4 y T7 son paralelizables tras T3; T5 antes de T6.
- Prerrequisitos de backend que pueden surgir (anotarlos, no asumirlos resueltos): `GET /bitacora` para la pantalla de Seguridad; CORS para el origen del front.
