import { TestBed, ComponentFixture } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SesionStore } from '@core/auth/sesion.store';
import { ShellComponent } from './shell';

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
      providers: [provideRouter([])],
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
    await TestBed.configureTestingModule({ imports: [ShellComponent], providers: [provideRouter([])] }).compileComponents();
    const fixture = TestBed.createComponent(ShellComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const pronto = [...el.querySelectorAll('.nav-i.pronto')];
    const textos = pronto.map((n) => n.textContent ?? '');
    for (const m of ['Reportes', 'Asistente IA', 'Mi bandeja', 'Documentos']) {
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
    await TestBed.configureTestingModule({ imports: [ShellComponent], providers: [provideRouter([])] }).compileComponents();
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

  it('el admin de plataforma ve Instituciones', async () => {
    const t = await render(jwt({ sub: 'u', role: 'admin_plataforma' }));
    expect(tiene(t, 'Instituciones')).toBe(true);
    expect(tiene(t, 'Cat\u00e1logos')).toBe(false);
  });
});
