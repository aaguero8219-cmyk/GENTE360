import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CarreraConfigComponent } from './carrera-config.component';
import { environment } from '@env/environment';

const api = `${environment.apiBase}/carrera`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };

describe('CarreraConfig campos numericos', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir() {
    const f = TestBed.createComponent(CarreraConfigComponent);
    await f.whenStable();
    http.expectOne(`${api}/parametros`).flush({ modoActivacion: 'SoloHistorico', regimen: null, tipoAprobacionId: null, diasAviso: [90, 30],
      fechaCorteLey9635: '2018-12-04', mesesValidezSalarioReferencia: 12 });
    http.expectOne(`${api}/reglas`).flush([]);
    http.expectOne(`${api}/parametros/cadenas`).flush([]);
    http.expectOne(`${api}/valor-punto`).flush([]);
    await tick(f);
    f.detectChanges();
    return f;
  }
  function poner(host: HTMLElement, id: string, v: string) {
    const i = host.querySelector<HTMLInputElement>('#' + id)!;
    i.value = v;
    i.dispatchEvent(new Event('input'));
  }
  async function ir(f: { detectChanges(): void; whenStable(): Promise<unknown> }, host: HTMLElement, tab: number) {
    host.querySelectorAll<HTMLButtonElement>('.tab')[tab].click();
    await f.whenStable();
    f.detectChanges();
  }

  it('tipear_un_monto_guarda_el_valor_del_punto', async () => {
    const f = await abrir();
    const host = f.nativeElement as HTMLElement;
    await ir(f, host, 2);
    poner(host, 'vp-monto', '1500.5');
    poner(host, 'vp-res', 'Resolucion 1');
    poner(host, 'vp-desde', '2026-07-01');
    await f.whenStable();
    host.querySelector<HTMLFormElement>('form[name="valor"]')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/valor-punto`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ monto: 1500.5, resolucion: 'Resolucion 1', vigenteDesde: '2026-07-01' });
    r.flush({ id: 1, monto: 1500.5, resolucion: 'Resolucion 1', vigenteDesde: '2026-07-01', vigenteHasta: null });
    await tick(f);
    http.expectOne(`${api}/valor-punto`).flush([]);
    await tick(f);
  });

  it('editar_meses_guarda_parametros', async () => {
    const f = await abrir();
    const host = f.nativeElement as HTMLElement;
    poner(host, 'cp-meses', '18');
    await f.whenStable();
    host.querySelector<HTMLFormElement>('form[name="parametros"]')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/parametros`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body.mesesValidezSalarioReferencia).toBe(18);
    r.flush({ modoActivacion: 'SoloHistorico', regimen: null, tipoAprobacionId: null, diasAviso: [90, 30], fechaCorteLey9635: '2018-12-04', mesesValidezSalarioReferencia: 18 });
    await tick(f);
  });

  it('dias_de_aviso_invalidos_se_avisan_y_no_se_guardan', async () => {
    const f = await abrir();
    const host = f.nativeElement as HTMLElement;
    poner(host, 'cp-dias', '30, x, 60');
    await f.whenStable();
    host.querySelector<HTMLFormElement>('form[name="parametros"]')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    http.expectNone(`${api}/parametros`);
    expect(host.textContent).toContain('x');
    expect(host.querySelector('[role="alert"]')?.textContent).toContain('inv');
  });

  it('editar_un_numerico_de_regla_guarda_la_regla', async () => {
    const f = await abrir();
    const host = f.nativeElement as HTMLElement;
    await ir(f, host, 1);
    host.querySelector<HTMLButtonElement>('.ph-act button')!.click();
    await f.whenStable(); f.detectChanges();
    poner(host, 'rg-tipo', 'Capacitacion');
    poner(host, 'rg-puntos', '2.5');
    poner(host, 'rg-anios', '3');
    poner(host, 'rg-norma', 'Ley X');
    poner(host, 'rg-desde', '2026-01-01');
    await f.whenStable();
    host.querySelector<HTMLFormElement>('form[name="regla"]')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/reglas`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body.puntosPorUnidad).toBe(2.5);
    expect(r.request.body.aniosVigencia).toBe(3);
    expect(r.request.body.horasPorPunto).toBeNull();
    r.flush({ id: 1, ...r.request.body });
    await tick(f);
    http.expectOne(`${api}/reglas`).flush([]);
    await tick(f);
  });
});
