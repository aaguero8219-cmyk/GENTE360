import { ChangeDetectionStrategy, Component, HostListener, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TemaService, Marca, Modo, Radio, Densidad } from '@core/tema/tema.service';
import { Autorizacion } from '@core/auth/autorizacion';
import { InstitucionActualService } from '@core/institucion/institucion-actual.service';
import { Notificacion, SeveridadNotificacion } from '@core/api/notificaciones.api';
import { NotificacionesStore } from '@core/notificaciones/notificaciones.store';
import { IconoComponent } from './icono';
import { ShellService } from './shell.service';
import { CarreraService } from '@features/carrera/carrera.service';
import { StepUpDialogComponent } from '@shared/step-up/step-up-dialog.component';

/** modulo (item): solo se muestra con ese modulo activo en la institucion, aun sin permiso fino (p. ej. custodia de planilla). */
/** permiso (item): uno, o una lista de la que basta cualquiera. */
/** carrera (item): solo se muestra con el modulo de Carrera Profesional activo (ModoActivacion). */
interface ItemNav { t: string; i: string; ruta: string; tag?: string; pronto?: boolean; permiso?: string | string[]; carrera?: boolean; solo?: 'institucion' | 'plataforma'; modulo?: string }
/** modulo: el grupo solo se muestra si la institucion tiene ese modulo activo (hoy solo planillas; la API lo exige igual). */
interface GrupoNav { g: string; items: ItemNav[]; modulo?: string }

/** Grupos del menu que la persona dejo abiertos en este navegador. */
const CLAVE_GRUPOS = 'g360.menu.grupos';

function gruposGuardados(): string[] {
  try {
    const x: unknown = JSON.parse(localStorage.getItem(CLAVE_GRUPOS) ?? '[]');
    return Array.isArray(x) ? x.filter((g): g is string => typeof g === 'string') : [];
  } catch { return []; }
}

/** Cascaron de las rutas protegidas: sidebar + topbar + pie + panel de tema. */
@Component({
  selector: 'g360-shell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, IconoComponent, StepUpDialogComponent],
  templateUrl: './shell.html',
  styleUrl: './shell.scss',
})
export class ShellComponent {
  protected readonly tema = inject(TemaService);
  protected readonly ctx = inject(ShellService);
  protected readonly panelAbierto = signal(false);
  protected readonly menuAbierto = signal(false);
  private readonly auth = inject(Autorizacion);
  private readonly institucion = inject(InstitucionActualService);
  private readonly router = inject(Router);
  /** Inyectarlo arranca el poll de notificaciones (solo mientras hay sesion). */
  protected readonly notif = inject(NotificacionesStore);
  protected readonly notifAbierto = signal(false);
  private readonly carrera = inject(CarreraService);

  protected readonly marcas: { v: Marca; fondo: string; titulo: string }[] = [
    { v: '', fondo: 'linear-gradient(135deg,#1e4fd8,#6d4bd8)', titulo: 'InnovaSoft' },
    { v: 'tema-ifam', fondo: 'linear-gradient(135deg,#13346e,#c9a84c)', titulo: 'IFAM institucional' },
    { v: 'tema-esmeralda', fondo: 'linear-gradient(135deg,#0f8f6f,#2fb98c)', titulo: 'Esmeralda' },
    { v: 'tema-uva', fondo: 'linear-gradient(135deg,#7a3ed6,#b23a94)', titulo: 'Uva' },
  ];

  /** Agrupado por TEMA: lo propio primero, luego lo del equipo y al final su configuracion. */
  protected readonly nav: GrupoNav[] = [
    { g: 'Trabajo', items: [
      { t: 'Inicio', i: 'inicio', ruta: '/inicio' },
      { t: 'Mi equipo', i: 'personas', ruta: '/mi-equipo', permiso: 'personas.ver' },
      { t: 'Mi bandeja', i: 'flujo', ruta: '/bandeja', pronto: true },
      { t: 'Reportes', i: 'rep', ruta: '/reportes', permiso: 'reportes.ver' },
      { t: 'Asistente IA', i: 'ia', ruta: '/asistente', pronto: true },
    ] },
    { g: 'Oficina Virtual', items: [
      { t: 'Mi portal', i: 'auto', ruta: '/portal' },
      { t: 'Mi expediente', i: 'exp', ruta: '/mi-expediente' },
      { t: 'Mis notificaciones', i: 'campana', ruta: '/mis-notificaciones' },
      { t: 'Mis datos', i: 'exp', ruta: '/mis-datos' },
      { t: 'Mis constancias', i: 'doc', ruta: '/mis-constancias' },
      { t: 'Mis constancias oficiales', i: 'doc', ruta: '/mis-constancias-oficiales' },
      { t: 'Mi carrera profesional', i: 'exp', ruta: '/mi-expediente/carrera', carrera: true },
      { t: 'Solicitar reconocimiento', i: 'exp', ruta: '/mi-expediente/carrera/solicitud', carrera: true },
      { t: 'Mis solicitudes de carrera', i: 'exp', ruta: '/mi-expediente/carrera/solicitudes', carrera: true },
      { t: 'Mis vacaciones', i: 'vac', ruta: '/mis-vacaciones' },
      { t: 'Mis permisos', i: 'vac', ruta: '/mis-permisos' },
      { t: 'Mis incapacidades', i: 'vac', ruta: '/mis-incapacidades' },
      { t: 'Marcar asistencia', i: 'vac', ruta: '/marcar' },
      { t: 'Mi asistencia', i: 'vac', ruta: '/mi-asistencia' },
      { t: 'Mis solicitudes de asistencia', i: 'vac', ruta: '/mis-solicitudes-asistencia', permiso: 'asistencia.marcar' },
      { t: 'Solicitar horas extra', i: 'vac', ruta: '/horas-extra/solicitar' },
      { t: 'Mis solicitudes de horas extra', i: 'vac', ruta: '/horas-extra/mis-solicitudes' },
      { t: 'Mi planilla', i: 'rep', ruta: '/mi-planilla', modulo: 'planillas' },
    ] },
    { g: 'Expediente', items: [
      { t: 'Personas', i: 'personas', ruta: '/personas' },
      { t: 'Verificaci\u00f3n de atestados', i: 'exp', ruta: '/bandeja-atestados', permiso: 'atestados.verificar' },
      { t: 'Aprobar datos', i: 'exp', ruta: '/actualizaciones/bandeja', permiso: 'actualizacion.aprobar' },
      { t: 'Constancias oficiales', i: 'doc', ruta: '/constancias/oficiales', permiso: 'constancias.emitir' },
      { t: 'Expediente 360', i: 'exp', ruta: '/expediente', pronto: true },
      { t: 'Documentos', i: 'doc', ruta: '/documentos', pronto: true },
    ] },
    { g: 'Carrera profesional', items: [
      { t: 'Simulador de carrera', i: 'exp', ruta: '/mi-expediente/carrera/simulador', carrera: true },
      { t: 'Constancia de carrera', i: 'exp', ruta: '/mi-expediente/carrera/constancia', carrera: true },
      { t: 'Solicitudes de carrera', i: 'exp', ruta: '/carrera/solicitudes', permiso: ['carrera.gestionar', 'carrera.resolver', 'carrera.ver'], carrera: true },
      { t: 'Recursos de carrera', i: 'exp', ruta: '/carrera/recursos', permiso: 'carrera.resolver', carrera: true },
      { t: 'Evaluaci\u00f3n anual', i: 'exp', ruta: '/carrera/evaluaciones', permiso: 'carrera.gestionar', carrera: true },
      { t: 'Salario de referencia', i: 'exp', ruta: '/carrera/salario-referencia', permiso: 'carrera.gestionar', carrera: true },
      { t: 'Novedades a planilla', i: 'rep', ruta: '/carrera/novedades', permiso: 'carrera.gestionar', carrera: true },
      { t: 'Reportes de carrera', i: 'rep', ruta: '/carrera/reportes', permiso: 'carrera.gestionar', carrera: true },
      { t: 'Migraci\u00f3n de carrera', i: 'exp', ruta: '/carrera/migracion', permiso: 'carrera.gestionar', carrera: true },
      // La configuracion de carrera NO depende del modo: es desde donde se activa el modulo.
      { t: 'Configuraci\u00f3n de carrera', i: 'param', ruta: '/carrera/configuracion', permiso: 'carrera.configurar' },
    ] },
    { g: 'Vacaciones', items: [
      { t: 'Vacaciones del equipo', i: 'vac', ruta: '/vacaciones/bandeja' },
      { t: 'Vacaciones colectivas', i: 'vac', ruta: '/vacaciones/colectivas', permiso: 'vacaciones.colectiva.generar' },
      { t: 'Aprobar vacaciones colectivas', i: 'vac', ruta: '/vacaciones/colectivas/aprobacion', permiso: 'vacaciones.colectiva.aprobar' },
      { t: 'Configuraci\u00f3n de vacaciones', i: 'vac', ruta: '/vacaciones/configuracion', permiso: 'vacaciones.configurar' },
    ] },
    { g: 'Permisos e incapacidades', items: [
      { t: 'Permisos del equipo', i: 'vac', ruta: '/permisos/bandeja' },
      { t: 'Configuraci\u00f3n de permisos', i: 'vac', ruta: '/permisos/configuracion', permiso: 'permisos.configurar' },
      { t: 'Configuraci\u00f3n de incapacidades', i: 'vac', ruta: '/incapacidades/configuracion', permiso: 'incapacidades.configurar' },
    ] },
    { g: 'Asistencia y horas extra', items: [
      { t: 'Asistencia del equipo', i: 'vac', ruta: '/asistencia/equipo', permiso: 'asistencia.ver' },
      { t: 'Solicitudes del equipo', i: 'vac', ruta: '/asistencia/solicitudes', permiso: 'asistencia.ver' },
      { t: 'Aprobar horas extra', i: 'vac', ruta: '/horas-extra/bandeja' },
      { t: 'Reporte de horas extra', i: 'rep', ruta: '/horas-extra/reporte', permiso: 'horas-extra.ver' },
      { t: 'Configuraci\u00f3n de horas extra', i: 'vac', ruta: '/horas-extra/configuracion', permiso: 'horas-extra.configurar' },
      { t: 'Jornadas y sitios', i: 'vac', ruta: '/parametrizacion/jornadas', permiso: 'asistencia.configurar' },
      { t: 'Jornada de nombramientos', i: 'exp', ruta: '/nombramientos/jornadas', permiso: 'personas.editar' },
    ] },
    { g: 'Acciones de personal', items: [
      { t: 'Proponer acci\u00f3n', i: 'exp', ruta: '/acciones-personal/proponer' },
      { t: 'Seguimiento de acciones', i: 'exp', ruta: '/acciones-personal/seguimiento' },
      { t: 'Aprobar acciones', i: 'exp', ruta: '/acciones-personal/bandeja' },
      { t: 'Cadenas de aprobaci\u00f3n', i: 'vac', ruta: '/acciones-personal/configuracion/aprobacion', permiso: 'acciones-personal.configurar' },
      { t: 'Tipos de acci\u00f3n', i: 'vac', ruta: '/acciones-personal/configuracion/tipos', permiso: 'acciones-personal.configurar' },
    ] },
    { g: 'Puestos y plazas', items: [
      { t: 'Plazas', i: 'exp', ruta: '/plazas', permiso: 'plazas.ver' },
      { t: 'Organigrama', i: 'param', ruta: '/organigrama', solo: 'institucion', permiso: 'organigrama.ver' },
      { t: 'Clasificaci\u00f3n de puestos', i: 'param', ruta: '/clasificacion', permiso: 'catalogos.editar' },
      { t: 'Manual de puestos', i: 'param', ruta: '/manual-puestos' },
      { t: 'Aprobar manual de puestos', i: 'param', ruta: '/manual-puestos/aprobacion', permiso: 'manual-puestos.aprobar' },
      { t: 'Par\u00e1metros del manual', i: 'param', ruta: '/manual-puestos/parametros' },
      { t: 'Grados acad\u00e9micos', i: 'param', ruta: '/manual-puestos/grados', permiso: 'catalogos.editar' },
      { t: 'Reclutamiento', i: 'param', ruta: '/reclutamiento', solo: 'institucion', permiso: 'reclutamiento.gestionar' },
    ] },
    { g: 'Planillas', modulo: 'planillas', items: [
      { t: 'Planillas', i: 'rep', ruta: '/planillas', permiso: 'planilla.ver' },
      { t: 'Personas de planilla', i: 'exp', ruta: '/planillas/personas', permiso: 'planilla.ver' },
      { t: 'Por revisar', i: 'rep', ruta: '/planillas/revision', permiso: 'planilla.revisar' },
      { t: 'Prec\u00e1lculo', i: 'rep', ruta: '/planillas/precalculo', permiso: 'planilla.ver' },
      { t: 'Rebajas', i: 'rep', ruta: '/planillas/rebajos/lotes', permiso: 'planilla.ver' },
      { t: 'Novedades de planilla', i: 'rep', ruta: '/planillas/novedades', permiso: 'planilla.ver' },
      { t: 'Datos faltantes', i: 'rep', ruta: '/planillas/datos-faltantes', permiso: 'planilla.ver' },
      { t: 'Calendario de pagos', i: 'vac', ruta: '/planillas/periodos', permiso: 'planilla.ver' },
      { t: 'Configuraci\u00f3n de planilla', i: 'param', ruta: '/planillas/configuracion', permiso: 'planilla.configurar' },
      { t: 'Par\u00e1metros de planilla', i: 'param', ruta: '/planillas/parametros', permiso: 'planilla.ver' },
      { t: 'Conceptos de planilla', i: 'rep', ruta: '/planillas/conceptos', permiso: 'planilla.ver' },
      { t: 'Pluses salariales', i: 'rep', ruta: '/planillas/pluses', permiso: 'planilla.ver' },
      { t: 'Escala salarial', i: 'rep', ruta: '/planillas/escalas', permiso: ['planilla.configurar', 'planilla.revisar'] },
      // La custodia no es un permiso: la opcion aparece con el modulo activo y la API valida la custodia vigente.
      { t: 'Accesos de planilla', i: 'seg', ruta: '/planillas/accesos', modulo: 'planillas' },
    ] },
    { g: 'Administraci\u00f3n', items: [
      { t: 'Parametrizaci\u00f3n', i: 'param', ruta: '/parametrizacion', solo: 'institucion' },
      { t: 'Cat\u00e1logos', i: 'param', ruta: '/catalogos', solo: 'institucion' },
      { t: 'Usuarios', i: 'seg', ruta: '/usuarios', permiso: 'usuarios.ver' },
      { t: 'Roles', i: 'seg', ruta: '/roles', permiso: 'roles.ver' },
      { t: 'Seguridad y bit\u00e1cora', i: 'seg', ruta: '/seguridad', permiso: 'bitacora.ver' },
      { t: 'Instituciones', i: 'param', ruta: '/instituciones', solo: 'plataforma' },
      { t: 'Normativa de planillas', i: 'param', ruta: '/planillas/normativa', solo: 'plataforma' },
    ] },
  ];

  /** Navegacion visible segun el rol (solo oculta; la API autoriza). */
  protected readonly navVisible = computed<GrupoNav[]>(() => {
    const inst = this.auth.esAdminInstitucion();
    const plat = this.auth.esAdminPlataforma();
    const modulos = this.institucion.modulos();
    const carreraActiva = this.carrera.moduloActivo();
    return this.nav
      .filter((g) => !g.modulo || modulos.includes(g.modulo))
      .map((g) => ({ ...g, items: g.items.filter((it) => (!it.solo || (it.solo === 'institucion' ? inst : plat)) && (!it.modulo || modulos.includes(it.modulo)) && (!it.permiso || [it.permiso].flat().some((p) => this.auth.tienePermiso(p))) && (!it.carrera || carreraActiva)) }))
      .filter((g) => g.items.length > 0);
  });

  private readonly url = signal(this.router.url);
  private readonly abiertos = signal<ReadonlySet<string>>(new Set(gruposGuardados()));

  /** Rutas del menu que contienen a otra del menu: se marcan solo con coincidencia exacta, para no resaltar dos opciones. */
  private readonly contenedoras = new Set(this.nav.flatMap((g) => g.items).map((i) => i.ruta)
    .filter((r, _, todas) => todas.some((o) => o.startsWith(r + '/'))));

  /** Grupo de la pantalla actual: gana la ruta mas especifica. */
  private readonly grupoActual = computed(() => {
    const u = this.url().split(/[?#]/)[0];
    let mejor = { g: 'Trabajo', largo: 0 };
    for (const g of this.navVisible()) for (const it of g.items)
      if ((u === it.ruta || u.startsWith(it.ruta + '/')) && it.ruta.length > mejor.largo) mejor = { g: g.g, largo: it.ruta.length };
    return mejor.g;
  });

  protected exacta(ruta: string): boolean { return this.contenedoras.has(ruta); }
  protected abierto(g: string): boolean { return this.abiertos().has(g); }

  protected alternarGrupo(g: string): void {
    const s = new Set(this.abiertos());
    if (!s.delete(g)) s.add(g);
    this.abiertos.set(s);
    try { localStorage.setItem(CLAVE_GRUPOS, JSON.stringify([...s])); } catch { /* solo se pierde el recuerdo */ }
  }

  constructor() {
    this.tema.aplicar();
    this.router.events.pipe(takeUntilDestroyed()).subscribe((e) => {
      if (e instanceof NavigationEnd) this.url.set(e.urlAfterRedirects);
    });
    // Abre el grupo de la pantalla actual sin cerrar los demas; tambien al cargar permisos o modulos, que cambian lo visible.
    effect(() => {
      this.url();
      const g = this.grupoActual();
      untracked(() => { if (!this.abiertos().has(g)) this.abiertos.set(new Set(this.abiertos()).add(g)); });
    });
    // Gating del menu de Carrera Profesional por ModoActivacion (silencioso si no hay acceso).
    void this.carrera.cargarModo();
  }

  protected iniciales(): string {
    return this.ctx.usuario().split(' ').map((s) => s[0]).slice(0, 2).join('');
  }

  protected iniOrg(): string {
    return this.ctx.organizacion().slice(0, 2).toUpperCase();
  }

  /** En <=1024 abre/cierra el cajon; en escritorio compacta el menu. */
  toggleMenu(forzar?: boolean): void {
    const movil = window.matchMedia?.('(max-width:1024px)').matches ?? false;
    if (movil) {
      const abrir = forzar ?? !document.body.classList.contains('menu-open');
      document.body.classList.toggle('menu-open', abrir);
      this.menuAbierto.set(abrir);
    } else if (forzar === undefined) {
      document.body.classList.toggle('menu-mini');
    }
  }

  @HostListener('document:keydown.escape')
  protected escape(): void {
    document.body.classList.remove('menu-open');
    this.menuAbierto.set(false);
    this.panelAbierto.set(false);
    this.notifAbierto.set(false);
  }

  protected alternarNotif(): void {
    const abrir = !this.notifAbierto();
    this.notifAbierto.set(abrir);
    if (abrir) void this.notif.refrescar();
  }

  protected claseSev(s: SeveridadNotificacion): string {
    return s === 'Error' ? 'b-er' : s === 'Aviso' ? 'b-av' : 'b-ok';
  }

  protected async abrirNotif(n: Notificacion): Promise<void> {
    this.notifAbierto.set(false);
    try { if (!n.leida) await this.notif.marcarLeida(n.id); } catch { /* igual se navega */ }
    if (n.ruta) await this.router.navigateByUrl(n.ruta);
  }

  protected setMarca(v: Marca) { this.tema.setMarca(v); }
  protected setModo(v: Modo) { this.tema.setModo(v); }
  protected setRadio(v: Radio) { this.tema.setRadio(v); }
  protected setDensidad(v: Densidad) { this.tema.setDensidad(v); }
}
