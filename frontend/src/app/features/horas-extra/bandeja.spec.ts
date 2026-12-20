import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaHorasExtraComponent } from './bandeja';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
const item = { id: 1, personaId: 5, personaNombre: 'Ana Mora', unidadId: 2, totalHoras: 3, costoEstimadoTotal: 5000, nivelActual: 1, fechaCreacion: '2026-12-08T10:00:00Z' };

describe('BandejaHorasExtra', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const abrir = async () => {
    const f = TestBed.createComponent(BandejaHorasExtraComponent);
    await f.whenStable();
    http.expectOne(r => r.url.startsWith(`${api}/horas-extra/bandeja`)).flush({ items: [item], total: 1 });
    await tick(f);
    f.detectChanges();
    return f;
  };
  const recargar = async (f: { whenStable(): Promise<unknown> }) => {
    await tick(f);
    http.expectOne(r => r.url.startsWith(`${api}/horas-extra/bandeja`)).flush({ items: [], total: 0 });
    await tick(f);
  };

  it('Lista_los_pendientes', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('Ana Mora');
    expect(el(f).textContent).toContain('5,000.00');
  });

  it('Aprobar_invoca_la_api_y_refresca', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="aprobar"]')!.click();
    const post = http.expectOne(`${api}/horas-extra/1/aprobar`);
    expect(post.request.method).toBe('POST');
    post.flush({});
    await recargar(f);
  });

  it('Aprobar_ante_409_muestra_el_error', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="aprobar"]')!.click();
    http.expectOne(`${api}/horas-extra/1/aprobar`).flush({ error: 'Ya no está en aprobación.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Ya no est');
  });

  it('Rechazar_pide_motivo_y_lo_envia', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="rechazar"]')!.click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'No procede';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/horas-extra/1/rechazar`);
    expect(post.request.body).toEqual({ motivo: 'No procede' });
    post.flush({});
    await recargar(f);
  });
});
