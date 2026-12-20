import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaActualizacionesComponent } from './bandeja-actualizaciones';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const item = (id: number) => ({
  solicitud: {
    id, personaId: 7, estado: 'Solicitada', justificacion: 'Error de digitaci\u00f3n', fechaCreacion: '2026-12-01T10:00:00Z',
    cambios: { Nombre: 'Anita', Beneficiarios: [{ Nombre: 'Luis', Identificacion: '1-1', Parentesco: 'Hijo', Porcentaje: 60 }] },
    valoresAnteriores: { Nombre: 'Ana', PrimerApellido: 'Mora' },
  },
  persona: { id: 7, nombre: 'Ana Mora' },
});
const URL = `${api}/actualizaciones/bandeja?pagina=1&tamano=20`;

describe('BandejaActualizaciones', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  async function abrir(items: object[] = [item(1)]) {
    const f = TestBed.createComponent(BandejaActualizacionesComponent);
    await f.whenStable();
    http.expectOne(URL).flush({ items, total: items.length });
    await tick(f);
    f.detectChanges();
    return f;
  }
  const click = (f: { nativeElement: unknown }, sel: string) => el(f).querySelector<HTMLElement>(sel)!.click();

  it('Muestra_el_diff_actual_vs_propuesto', async () => {
    const f = await abrir();
    const t = el(f).textContent!;
    expect(t).toContain('Ana Mora');
    expect(t).toContain('Anita');
    expect(t).toContain('Luis');
    expect(t).toContain('Error de digitaci\u00f3n');
    expect(t).toContain('60%');
  });

  it('Aprobar_llama_al_API_y_recarga', async () => {
    const f = await abrir();
    click(f, 'button[name="aprobar"]');
    http.expectOne(`${api}/actualizaciones/1/aprobar`).flush({});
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
    const r = http.expectOne(`${api}/actualizaciones/1/rechazar`);
    expect(r.request.body).toEqual({ motivo: 'No procede' });
    r.flush({});
    await tick(f);
    http.expectOne(URL).flush({ items: [], total: 0 });
    await tick(f);
  });

  it('Sin_permiso_muestra_mensaje', async () => {
    const f = TestBed.createComponent(BandejaActualizacionesComponent);
    await f.whenStable();
    http.expectOne(URL).flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('No tiene permiso');
    expect(el(f).textContent).toContain('actualizaci\u00f3n');
  });
});
