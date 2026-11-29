import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { DashboardComponent } from './dashboard';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/personas`;
const q = (x: { urlWithParams: string }) => new URL(x.urlWithParams).searchParams;

describe('Dashboard', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  const pagina = (total: number) => ({ items: [], total, pagina: 1, tamano: 1 });

  it('Dashboard_muestra_contadores_reales', async () => {
    const f = TestBed.createComponent(DashboardComponent);
    await f.whenStable();
    const totales: Record<string, number> = { Activo: 12, Pasivo: 3, Preingreso: 5 };
    for (const estado of Object.keys(totales)) {
      const r = http.expectOne((x) => x.url.split('?')[0] === base && q(x).get('estado') === estado);
      expect(q(r.request).get('tamano')).toBe('1');
      r.flush(pagina(totales[estado]));
    }
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    const val = (k: string) => el.querySelector(`[data-kpi="${k}"] .kv`)?.textContent?.trim();
    expect(val('activas')).toBe('12');
    expect(val('pasivas')).toBe('3');
    expect(val('preingreso')).toBe('5');
    expect(el.textContent).toContain('Pr\u00f3ximamente');
  });

  it('Dashboard_muestra_guion_si_falla_un_conteo', async () => {
    const f = TestBed.createComponent(DashboardComponent);
    await f.whenStable();
    http.expectOne((x) => q(x).get('estado') === 'Activo').flush(pagina(7));
    http.expectOne((x) => q(x).get('estado') === 'Pasivo').flush('x', { status: 500, statusText: 'err' });
    http.expectOne((x) => q(x).get('estado') === 'Preingreso').flush(pagina(1));
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('[data-kpi="activas"] .kv')?.textContent?.trim()).toBe('7');
    expect(el.querySelector('[data-kpi="pasivas"] .kv')?.textContent?.trim()).toBe('\u2014');
  });
});
