import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaPermisosComponent } from './bandeja-permisos';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const item = (id: number) => ({
  id, personaId: 7, personaNombre: 'Ana Mora', unidadId: 3, tipoPermisoId: 1, tipoNombre: 'Licencia sin goce', unidad: 'Dias',
  fechaInicio: '2026-12-07', fechaFin: '2026-12-11', cantidad: 5, fechaCreacion: '2026-11-30T10:00:00Z',
});
const URL = `${api}/permisos/bandeja?pagina=1&tamano=20`;

describe('BandejaPermisos', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  async function abrir(items: object[] = [item(1)]) {
    const f = TestBed.createComponent(BandejaPermisosComponent);
    await f.whenStable();
    http.expectOne(URL).flush({ items, total: items.length });
    await tick(f);
    f.detectChanges();
    return f;
  }
  const click = (f: { nativeElement: unknown }, sel: string) => el(f).querySelector<HTMLElement>(sel)!.click();

  it('Lista_los_pendientes', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('Ana Mora');
    expect(el(f).textContent).toContain('Licencia sin goce');
  });

  it('Aprobar_llama_al_API_y_recarga', async () => {
    const f = await abrir();
    click(f, 'button[name="aprobar"]');
    http.expectOne(`${api}/permisos/1/aprobar`).flush({});
    await tick(f);
    http.expectOne(URL).flush({ items: [], total: 0 });
    await tick(f);
  });

  it('Rechazar_pide_motivo_y_lo_envia', async () => {
    const f = await abrir();
    click(f, 'button[name="rechazar"]');
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'No procede';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('g360-motivo-form form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/permisos/1/rechazar`);
    expect(r.request.body).toEqual({ motivo: 'No procede' });
    r.flush({});
    await tick(f);
    http.expectOne(URL).flush({ items: [], total: 0 });
    await tick(f);
  });
});
