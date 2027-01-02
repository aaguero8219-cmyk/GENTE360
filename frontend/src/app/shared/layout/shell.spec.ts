import { TestBed, ComponentFixture } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { SesionStore } from '@core/auth/sesion.store';
import { NotificacionesApi } from '@core/api/notificaciones.api';
import { InstitucionActualService } from '@core/institucion/institucion-actual.service';
import { ShellComponent } from './shell';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CarreraService, ModoActivacion } from '@features/carrera/carrera.service';
import { computed, signal } from '@angular/core';

const notifVacia = { provide: NotificacionesApi, useValue: { conteo: async () => ({ noLeidas: 0 }), listar: async () => ({ items: [], total: 0, pagina: 1, tamano: 6 }), marcarLeida: async () => {}, leerTodas: async () => ({ marcadas: 0 }) } };

function carreraMock(modo: ModoActivacion | null = null) {
  const m = signal<ModoActivacion | null>(modo);
  return { provide: CarreraService, useValue: { modo: m, moduloActivo: computed(() => m() !== null && m() !== 'Inactivo'), cargarModo: async () => {} } };
}

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}


describe('ShellComponent', () => {
  const matchMediaOriginal = window.matchMedia;
  afterEach(() => {
    vi.restoreAllMocks();
    Object.defineProperty(window, 'matchMedia', { configurable: true, writable: true, value: matchMediaOriginal });
    document.body.className = '';
  });
  let fixture: ComponentFixture<ShellComponent>;
  let el: HTMLElement;

  beforeEach(async () => {
    localStorage.clear();
    document.body.className = '';
    await TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([]), notifVacia, carreraMock()],
    }).compileComponents();
    fixture = TestBed.createComponent(ShellComponent);
    el = fixture.nativeElement;
    await fixture.whenStable();
  });

  function movil(si: boolean) {
    Object.defineProperty(window, 'matchMedia', { configurable: true, writable: true, value: (q: string) => ({ matches: si, media: q, addEventListener() {}, removeEventListener() {} }) as unknown as MediaQueryList });
  }

  it('renderiza sidebar, topbar, main con router-outlet y pie', () => {
    expect(el.querySelector('aside.side')).not.toBeNull();
    expect(el.querySelector('header.top')).not.toBeNull();
    expect(el.querySelector('main.main router-outlet')).not.toBeNull();
    expect(el.querySelector('footer.foot')).not.toBeNull();
  });

  it('a <=1024 el boton hamburguesa abre el cajon (menu-open) y el velo lo cierra', async () => {
    movil(true);
    (el.querySelector('.burg') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(document.body.classList.contains('menu-open')).toBe(true);
    (el.querySelector('.side-ov') as HTMLElement).click();
    await fixture.whenStable();
    expect(document.body.classList.contains('menu-open')).toBe(false);
  });

  it('en escritorio el toggle compacta el menu (menu-mini)', async () => {
    movil(false);
    (el.querySelector('.burg') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(document.body.classList.contains('menu-mini')).toBe(true);
    expect(document.body.classList.contains('menu-open')).toBe(false);
  });

  it('el panel de tema abre y cambiar una preferencia aplica la clase', async () => {
    const panel = el.querySelector('.tema-panel') as HTMLElement;
    expect(panel.classList.contains('open')).toBe(false);
    (el.querySelector('.tema-fab') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(panel.classList.contains('open')).toBe(true);
    (el.querySelector('#tpModo button[data-modo="oscuro"]') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(document.body.classList.contains('oscuro')).toBe(true);
    expect(el.querySelector('#tpModo button[data-modo="oscuro"]')!.classList.contains('on')).toBe(true);
  });
});

describe('ShellComponent menu', () => {
  it('Menu_marca_modulos_fuera_de_alcance_como_proximamente', async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({ imports: [ShellComponent], providers: [provideRouter([]), notifVacia, carreraMock()] }).compileComponents();
    const fixture = TestBed.createComponent(ShellComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const pronto = [...el.querySelectorAll('.nav-i.pronto')];
    const textos = pronto.map((n) => n.textContent ?? '');
    for (const m of ['Asistente IA', 'Mi bandeja', 'Documentos']) {
      expect(textos.some((t) => t.includes(m))).toBe(true);
    }
    expect(pronto.every((n) => n.tagName !== 'A' && n.getAttribute('aria-disabled') === 'true')).toBe(true);
    expect(pronto.every((n) => (n.textContent ?? '').includes('Pr\u00f3ximamente'))).toBe(true);
    const activos = [...el.querySelectorAll('a.nav-i')].map((n) => n.textContent ?? '');
    for (const m of ['Inicio', 'Personas', 'Mi portal', 'Vacaciones', 'Mis vacaciones']) expect(activos.some((t) => t.includes(m))).toBe(true);
  });
});

describe('ShellComponent menu por rol', () => {
  async function render(token: string | null) {
    localStorage.clear();
    await TestBed.configureTestingModule({ imports: [ShellComponent], providers: [provideRouter([]), notifVacia, carreraMock()] }).compileComponents();
    if (token) TestBed.inject(SesionStore).entrar(token);
    const fixture = TestBed.createComponent(ShellComponent);
    await fixture.whenStable();
    return [...(fixture.nativeElement as HTMLElement).querySelectorAll('a.nav-i')].map((n) => n.textContent ?? '');
  }
  const tiene = (t: string[], m: string) => t.some((x) => x.includes(m));

  it('un usuario no admin no ve Parametrizacion, Catalogos ni Instituciones', async () => {
    const t = await render(jwt({ sub: 'u', institucion_id: 'i1', role: 'rrhh' }));
    expect(tiene(t, 'Personas')).toBe(true);
    for (const m of ['Parametrizaci\u00f3n', 'Cat\u00e1logos', 'Instituciones']) expect(tiene(t, m)).toBe(false);
  });

  it('el admin de institucion ve Parametrizacion y Catalogos, no Instituciones', async () => {
    const t = await render(jwt({ sub: 'u', institucion_id: 'i1', role: 'admin' }));
    expect(tiene(t, 'Parametrizaci\u00f3n')).toBe(true);
    expect(tiene(t, 'Cat\u00e1logos')).toBe(true);
    expect(tiene(t, 'Instituciones')).toBe(false);
  });

  it('Seguridad y bitacora aparece como enlace activo solo con el permiso bitacora.ver', async () => {
    const con = await render(jwt({ sub: 'u', institucion_id: 'i1', role: 'rrhh', permisos: ['bitacora.ver'] }));
    expect(tiene(con, 'Seguridad y bit\u00e1cora')).toBe(true);
  });

  it('Seguridad y bitacora aparece con el comodin de admin', async () => {
    const t = await render(jwt({ sub: 'u', institucion_id: 'i1', role: 'admin', permisos: ['*'] }));
    expect(tiene(t, 'Seguridad y bit\u00e1cora')).toBe(true);
  });

  it('Seguridad y bitacora no aparece sin el permiso', async () => {
    const t = await render(jwt({ sub: 'u', institucion_id: 'i1', role: 'rrhh', permisos: ['personas.ver'] }));
    expect(tiene(t, 'Seguridad y bit\u00e1cora')).toBe(false);
  });

  it('las_dos_bandejas_de_asistencia_tienen_etiquetas_distintas', async () => {
    const t = await render(jwt({ sub: 'u', institucion_id: 'i1', role: 'rrhh', permisos: ['asistencia.ver', 'asistencia.marcar'] }));
    expect(tiene(t, 'Solicitudes del equipo')).toBe(true);
    expect(t.some((x) => x.trim() === 'Mis solicitudes de asistencia')).toBe(true);
    expect(t.some((x) => x.trim() === 'Solicitudes de asistencia')).toBe(false);
  });

  it('Mis_solicitudes_de_asistencia_requiere_asistencia_marcar', async () => {
    const t = await render(jwt({ sub: 'u', institucion_id: 'i1', role: 'rrhh', permisos: ['asistencia.ver'] }));
    expect(t.some((x) => x.trim() === 'Mis solicitudes de asistencia')).toBe(false);
    expect(tiene(t, 'Solicitudes del equipo')).toBe(true);
  });

  it('el admin de plataforma ve Instituciones', async () => {
    const t = await render(jwt({ sub: 'u', role: 'admin_plataforma' }));
    expect(tiene(t, 'Instituciones')).toBe(true);
    expect(tiene(t, 'Cat\u00e1logos')).toBe(false);
  });
});

describe('ShellComponent menu Carrera Profesional', () => {
  async function render(modo: ModoActivacion | null, permisos: string[]) {
    TestBed.resetTestingModule();
    localStorage.clear();
    await TestBed.configureTestingModule({ imports: [ShellComponent], providers: [provideRouter([]), notifVacia, carreraMock(modo)] }).compileComponents();
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u', institucion_id: 'i1', role: 'rrhh', permisos }));
    const fixture = TestBed.createComponent(ShellComponent);
    await fixture.whenStable();
    return [...(fixture.nativeElement as HTMLElement).querySelectorAll('a.nav-i')].map((n) => n.textContent ?? '');
  }
  const tiene = (t: string[], m: string) => t.some((x) => x.includes(m));

  it('menu_oculto_si_modulo_inactivo', async () => {
    const t = await render('Inactivo', ['carrera.gestionar']);
    expect(tiene(t, 'Mi carrera')).toBe(false);
    expect(tiene(t, 'Reportes de carrera')).toBe(false);
    expect(tiene(t, 'Migraci\u00f3n de carrera')).toBe(false);
  });

  it('menu_visible_si_modulo_activo_segun_permiso', async () => {
    const t = await render('Completo', ['carrera.gestionar']);
    expect(tiene(t, 'Mi carrera')).toBe(true);
    expect(tiene(t, 'Reportes de carrera')).toBe(true);
    const sin = await render('Completo', []);
    expect(tiene(sin, 'Reportes de carrera')).toBe(false);
  });
});

describe('ShellComponent menu Carrera con servicio real', () => {
  async function render(modo: string) {
    TestBed.resetTestingModule();
    localStorage.clear();
    await TestBed.configureTestingModule({ imports: [ShellComponent], providers: [provideRouter([]), notifVacia, provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u', institucion_id: 'i1', role: 'rrhh', permisos: ['carrera.gestionar'] }));
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ShellComponent);
    http.expectOne((r) => r.url.endsWith('/carrera/parametros')).flush({ modoActivacion: modo, regimen: null, tipoAprobacionId: null, diasAviso: [30],
      fechaCorteLey9635: '2018-12-04', mesesValidezSalarioReferencia: 12 });
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
    return [...(fixture.nativeElement as HTMLElement).querySelectorAll('a.nav-i')].map((n) => n.textContent ?? '');
  }

  it('el_shell_carga_el_modo_real_y_el_menu_aparece_si_esta_activo', async () => {
    const t = await render('Completo');
    expect(t.some((x) => x.includes('Mi carrera'))).toBe(true);
    expect(t.some((x) => x.includes('Reportes de carrera'))).toBe(true);
  });

  it('el_shell_carga_el_modo_real_y_el_menu_se_oculta_si_esta_inactivo', async () => {
    const t = await render('Inactivo');
    expect(t.some((x) => x.includes('Mi carrera'))).toBe(false);
    expect(t.some((x) => x.includes('Reportes de carrera'))).toBe(false);
  });
});

describe('ShellComponent campana', () => {
  const marcadas: number[] = [];
  const apiMock = {
    conteo: async () => ({ noLeidas: 3 }),
    listar: async () => ({ items: [
      { id: 7, tipo: 't', severidad: 'Aviso', titulo: 'Vacaciones aprobadas', cuerpo: '', ruta: '/mis-vacaciones', leida: false, fechaCreacion: '2026-12-01T10:00:00Z' },
    ], total: 1, pagina: 1, tamano: 6 }),
    marcarLeida: async (id: number) => { marcadas.push(id); },
    leerTodas: async () => ({ marcadas: 0 }),
  };

  async function abrir() {
    localStorage.clear();
    marcadas.length = 0;
    await TestBed.configureTestingModule({ imports: [ShellComponent], providers: [provideRouter([]), { provide: NotificacionesApi, useValue: apiMock }] }).compileComponents();
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u', institucion_id: 'i1', role: 'rrhh' }));
    const fixture = TestBed.createComponent(ShellComponent);
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('pinta_el_conteo_y_el_dropdown_marca_leida_y_navega', async () => {
    const fixture = await abrir();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('#campana-n')?.textContent?.trim()).toBe('3');
    expect(el.querySelector('.top-ico .pt')).not.toBeNull();
    const nav = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    (el.querySelector('#campana') as HTMLButtonElement).click();
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
    fixture.detectChanges();
    expect(el.querySelector('#ver-todas')).not.toBeNull();
    const item = el.querySelector('.notif-it') as HTMLButtonElement;
    expect(item.textContent).toContain('Vacaciones aprobadas');
    item.click();
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
    expect(marcadas).toEqual([7]);
    expect(nav).toHaveBeenCalledWith('/mis-vacaciones');
  });

  it('sin_no_leidas_no_pinta_el_punto', async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({ imports: [ShellComponent], providers: [provideRouter([]), notifVacia, carreraMock()] }).compileComponents();
    const fixture = TestBed.createComponent(ShellComponent);
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).querySelector('.top-ico .pt')).toBeNull();
  });
});

describe('ShellComponent menu de planillas', () => {
  async function render(permisos: string[], modulos: string[]) {
    localStorage.clear();
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([]), notifVacia,
        { provide: InstitucionActualService, useValue: { modulos: signal(modulos), terminologia: signal({}), nombre: signal('') } }],
    }).compileComponents();
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u', institucion_id: 'i1', role: 'admin', permisos }));
    const fixture = TestBed.createComponent(ShellComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    return {
      grupos: [...el.querySelectorAll('.nav-grupo')].map((n) => (n.textContent ?? '').trim()),
      enlaces: [...el.querySelectorAll('a.nav-i')].map((n) => n.getAttribute('href') ?? ''),
    };
  }

  it('con_el_modulo_activo_y_planilla_ver_muestra_el_grupo', async () => {
    const r = await render(['*', 'planilla.ver'], ['expediente', 'planillas']);
    expect(r.grupos).toContain('Planillas');
    expect(r.enlaces).toContain('/planillas');
  });

  it('con_el_modulo_inactivo_no_lo_muestra_aunque_tenga_el_permiso', async () => {
    const r = await render(['*', 'planilla.ver'], ['expediente']);
    expect(r.grupos).not.toContain('Planillas');
    expect(r.enlaces).not.toContain('/planillas');
  });

  it('el_comodin_de_admin_no_basta_para_ver_planillas', async () => {
    const r = await render(['*'], ['planillas']);
    expect(r.enlaces).not.toContain('/planillas');
    expect(r.enlaces).not.toContain('/planillas/parametros');
  });

  it('los_demas_grupos_no_dependen_de_la_lista_de_modulos', async () => {
    const r = await render(['*'], []);
    for (const g of ['Trabajo', 'Oficina Virtual', 'Expediente', 'Vacaciones', 'Permisos e incapacidades', 'Asistencia y horas extra', 'Acciones de personal', 'Puestos y plazas', 'Administraci\u00f3n']) expect(r.grupos).toContain(g);
  });

  it('las_opciones_del_grupo_dependen_de_los_permisos_de_planilla', async () => {
    const soloVer = await render(['planilla.ver'], ['planillas']);
    expect(soloVer.enlaces).toContain('/planillas/parametros');
    expect(soloVer.enlaces).toContain('/planillas/conceptos');
    expect(soloVer.enlaces).not.toContain('/planillas/configuracion');
    expect(soloVer.enlaces).toContain('/planillas/pluses');
    const conConfigurar = await render(['planilla.ver', 'planilla.configurar'], ['planillas']);
    expect(conConfigurar.enlaces).toContain('/planillas/configuracion');
    expect(conConfigurar.enlaces).toContain('/planillas/pluses');
  });

  it('precalculo_y_rebajas_aparecen_con_planilla_ver', async () => {
    const r = await render(['planilla.ver'], ['planillas']);
    expect(r.enlaces).toContain('/planillas/precalculo');
    expect(r.enlaces).toContain('/planillas/rebajos/lotes');
    expect((await render([], ['planillas'])).enlaces).not.toContain('/planillas/precalculo');
  });

  it('escala_salarial_aparece_con_configurar_o_revisar_y_no_con_solo_ver', async () => {
    expect((await render(['planilla.ver'], ['planillas'])).enlaces).not.toContain('/planillas/escalas');
    expect((await render(['planilla.configurar'], ['planillas'])).enlaces).toContain('/planillas/escalas');
    expect((await render(['planilla.revisar'], ['planillas'])).enlaces).toContain('/planillas/escalas');
  });

  it('accesos_de_planilla_solo_aparece_con_el_modulo_activo', async () => {
    expect((await render([], ['planillas'])).enlaces).toContain('/planillas/accesos');
    expect((await render([], ['expediente'])).enlaces).not.toContain('/planillas/accesos');
  });

  it('la_normativa_nacional_no_aparece_en_una_institucion', async () => {
    const r = await render(['*', 'planilla.ver'], ['planillas']);
    expect(r.enlaces).not.toContain('/planillas/normativa');
  });
});

describe('ShellComponent menu de plataforma', () => {
  it('la_plataforma_ve_la_normativa_nacional_de_planillas', async () => {
    localStorage.clear();
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([]), notifVacia,
        { provide: InstitucionActualService, useValue: { modulos: signal([]), terminologia: signal({}), nombre: signal('') } }],
    }).compileComponents();
    TestBed.inject(SesionStore).entrar(jwt({ sub: '1', role: 'admin_plataforma' }));
    const fixture = TestBed.createComponent(ShellComponent);
    await fixture.whenStable();
    const enlaces = [...(fixture.nativeElement as HTMLElement).querySelectorAll('a.nav-i')].map((n) => n.getAttribute('href') ?? '');
    expect(enlaces).toContain('/planillas/normativa');
  });
});

describe('ShellComponent menu agrupado por tema', () => {
  async function render(url = '/inicio', guardado?: string) {
    localStorage.clear();
    if (guardado) localStorage.setItem('g360.menu.grupos', guardado);
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [provideRouter([{ path: '**', children: [] }]), notifVacia, carreraMock('Completo'),
        { provide: InstitucionActualService, useValue: { modulos: signal(['planillas']), terminologia: signal({}), nombre: signal('') } }],
    }).compileComponents();
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u', institucion_id: 'i1', role: 'admin', permisos: ['*', 'planilla.ver'] }));
    const router = TestBed.inject(Router);
    await router.navigateByUrl(url);
    const f = TestBed.createComponent(ShellComponent);
    await f.whenStable();
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const boton = (g: string) => [...el.querySelectorAll<HTMLButtonElement>('button.nav-grupo')].find((b) => b.textContent?.trim() === g)!;
    const rutas = (g: string) => [...el.querySelector('#' + boton(g).getAttribute('aria-controls'))!.querySelectorAll('a')].map((a) => a.getAttribute('href')!);
    const abiertos = () => [...el.querySelectorAll('button.nav-grupo[aria-expanded=true]')].map((b) => b.textContent?.trim());
    return { f, el, router, boton, rutas, abiertos };
  }

  it('cada_tema_reune_lo_propio_lo_del_equipo_y_su_configuracion', async () => {
    const { rutas } = await render();
    expect(rutas('Vacaciones')).toEqual(['/vacaciones/bandeja', '/vacaciones/colectivas', '/vacaciones/colectivas/aprobacion', '/vacaciones/configuracion']);
    const carrera = rutas('Carrera profesional');
    expect(carrera.length).toBe(10);
    expect(carrera.every((r) => r.includes('carrera'))).toBe(true);
    for (const r of ['/personas', '/bandeja-atestados']) expect(rutas('Expediente')).toContain(r);
  });

  it('oficina_virtual_reune_lo_propio_mi_y_mis_y_las_solicitudes_propias', async () => {
    const { el, rutas } = await render();
    const grupos = [...el.querySelectorAll('button.nav-grupo')].map((b) => b.textContent?.trim());
    expect(grupos.slice(0, 2)).toEqual(['Trabajo', 'Oficina Virtual']);
    const ov = rutas('Oficina Virtual');
    for (const r of ['/portal', '/mi-expediente', '/mi-expediente/carrera', '/marcar', '/mi-asistencia', '/mis-notificaciones', '/mis-datos', '/mis-constancias', '/mis-constancias-oficiales', '/mi-expediente/carrera/solicitud', '/mi-expediente/carrera/solicitudes', '/mis-vacaciones', '/mis-permisos', '/mis-incapacidades', '/mis-solicitudes-asistencia', '/horas-extra/solicitar', '/horas-extra/mis-solicitudes']) expect(ov).toContain(r);
    const mis = [...el.querySelectorAll('a.nav-i')].filter((a) => /^Mis? /.test((a.textContent ?? '').trim()) && !/^Mi (equipo|bandeja)/.test((a.textContent ?? '').trim())).map((a) => a.getAttribute('href')!);
    expect(mis.length).toBeGreaterThan(0);
    expect(mis.every((r) => ov.includes(r))).toBe(true);
  });

  it('abre_el_grupo_de_la_pantalla_actual_y_marca_una_sola_opcion', async () => {
    const { f, el, router, abiertos } = await render('/mi-expediente/carrera/simulador');
    expect(abiertos()).toEqual(['Carrera profesional']);
    expect([...el.querySelectorAll('a.nav-i.on')].map((a) => a.getAttribute('href'))).toEqual(['/mi-expediente/carrera/simulador']);
    await router.navigateByUrl('/mis-vacaciones');
    await f.whenStable();
    f.detectChanges();
    expect(abiertos()).toEqual(['Oficina Virtual', 'Carrera profesional']);
  });

  it('recuerda_los_grupos_abiertos_y_tolera_un_valor_danado', async () => {
    const { f, boton, abiertos } = await render();
    boton('Vacaciones').click();
    await f.whenStable();
    f.detectChanges();
    expect(abiertos()).toContain('Vacaciones');
    expect(JSON.parse(localStorage.getItem('g360.menu.grupos')!)).toContain('Vacaciones');
    expect((await render('/inicio', '["Vacaciones"]')).abiertos()).toEqual(['Trabajo', 'Vacaciones']);
    expect((await render('/inicio', '{mal')).abiertos()).toEqual(['Trabajo']);
  });
});
