import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaVacacionesComponent } from './bandeja-vacaciones';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const item = (id: number) => ({
  id, personaNombre: 'Ana Mora', unidadId: 3, fechaDesde: '2026-12-07', fechaHasta: '2026-12-11', diasHabiles: 5,
  fechaCreacion: '2026-11-30T10:00:00Z',
});

describe('BandejaVacaciones', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  async function abrir(items = [item(1)]) {
    const f = TestBed.createComponent(BandejaVacacionesComponent);
    await f.whenStable();
    const req = http.expectOne(r => r.url.startsWith(`${api}/vacaciones/bandeja`));
    expect(req.request.url).toContain('pagina=1');
    req.flush({ items, total: items.length });
    await tick(f);
    f.detectChanges();
    return f;
  }
  const recargar = async (f: { whenStable(): Promise<unknown> }, items: unknown[] = []) => {
    await tick(f);
    http.expectOne(r => r.url.startsWith(`${api}/vacaciones/bandeja`)).flush({ items, total: items.length });
    await tick(f);
  };

  it('Lista_los_pendientes', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('Ana Mora');
  });

  const madre = { ...item(1), tipo: 'Madre', boletaMadreId: null, dias: [{ fecha: '2026-12-07', fraccion: 1 }, { fecha: '2026-12-08', fraccion: 0.5 }] };
  const hija = { ...item(2), tipo: 'Hija', boletaMadreId: 1, diasHabiles: 1, dias: [{ fecha: '2026-12-08', fraccion: 0.5 }] };

  it('Distingue_la_boleta_madre_del_reintegro_hija', async () => {
    const f = await abrir([madre, hija]);
    const filas = [...el(f).querySelectorAll('tbody tr')];
    expect(filas.length).toBe(2);
    expect(filas[0].textContent).toContain('Vacaciones');
    expect(filas[0].textContent).toContain('2026-12-07');
    expect(filas[0].textContent).not.toContain('Reintegro');
    expect(filas[1].textContent).toContain('Reintegro de la boleta #1');
    expect(filas[1].textContent).toContain('2026-12-08 (0.5)');
    expect(filas[1].querySelectorAll('td')[2].textContent).not.toContain('2026-12-07');
  });

  it('Aprobar_un_reintegro_usa_el_mismo_endpoint', async () => {
    const f = await abrir([hija]);
    el(f).querySelector<HTMLButtonElement>('button[name="aprobar"]')!.click();
    const post = http.expectOne(`${api}/vacaciones/2/aprobar`);
    post.flush({});
    await recargar(f);
  });

  it('Vacia_muestra_nota', async () => {
    const f = await abrir([]);
    expect(el(f).textContent).toContain('No hay solicitudes');
  });

  it('Aprobar_invoca_la_api_y_refresca', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="aprobar"]')!.click();
    const post = http.expectOne(`${api}/vacaciones/1/aprobar`);
    expect(post.request.method).toBe('POST');
    post.flush({});
    await recargar(f);
  });

  it('Rechazar_pide_motivo_y_lo_envia', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="rechazar"]')!.click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'Periodo cerrado';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/vacaciones/1/rechazar`);
    expect(post.request.body).toEqual({ motivo: 'Periodo cerrado' });
    post.flush({});
    await recargar(f);
  });
});
