import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { RevisionPlanillaComponent } from './revision';
import { botones, esperar, jwt, pulsar } from './planillas.testing';

const base = `${environment.apiBase}/planillas`;
const rebajo = { tipo: 'rebajo', id: 31, personaId: 3, persona: 'Ana Mora', detalle: 'Rebaja PENSION (MontoFijo)', respaldo: 'Oficio 1', vigenteDesde: '2026-12-01', propuestoEn: '2026-11-02T00:00:00Z', impedimento: null, alertas: [] };
const lote = { tipo: 'lote_rebajos', id: 12, personaId: 0, persona: 'rebajas.csv', detalle: 'Lote de rebajas: 2 v\u00e1lidas, 1 con error', respaldo: '', vigenteDesde: '2026-12-30', propuestoEn: '2026-12-30T10:00:00Z', impedimento: null, alertas: [] };

describe('Revision de rebajas y lotes', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(lista: unknown[]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos: ['planilla.ver', 'planilla.revisar'] }));
    const f = TestBed.createComponent(RevisionPlanillaComponent);
    await f.whenStable();
    http.expectOne(`${base}/revision`).flush(lista);
    await esperar(f);
    return { f, el: f.nativeElement as HTMLElement };
  }

  it('un_lote_no_se_muestra_como_credito_fiscal', async () => {
    const { el } = await abrir([lote]);
    expect(el.textContent).toContain('Lote de rebajas');
    expect(el.textContent).not.toContain('Cr\u00e9dito fiscal:');
    expect(el.querySelector('a')?.getAttribute('href')).toContain('/planillas/rebajos/lotes');
  });

  it('aprobar_un_lote_usa_la_ruta_del_lote', async () => {
    const { f, el } = await abrir([lote]);
    pulsar(el, 'Aprobar');
    http.expectOne(`${base}/revision/rebajos/lotes/12/aprobar`).flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/revision`).flush([]);
  });

  it('rechazar_un_lote_pide_motivo_y_usa_la_ruta_del_lote', async () => {
    const { f, el } = await abrir([lote]);
    pulsar(el, 'Rechazar');
    await esperar(f);
    (el.querySelector('#rv-texto') as HTMLInputElement).value = 'Errores';
    (el.querySelector('#rv-texto') as HTMLInputElement).dispatchEvent(new Event('input'));
    pulsar(el, 'Confirmar rechazo');
    const r = http.expectOne(`${base}/revision/rebajos/lotes/12/rechazar`);
    expect(r.request.body).toEqual({ motivo: 'Errores' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/revision`).flush([]);
  });

  it('una_rebaja_suelta_se_aprueba_por_su_tipo_con_la_version_vista', async () => {
    const { f, el } = await abrir([rebajo]);
    expect(el.textContent).toContain('Rebaja: Rebaja PENSION');
    pulsar(el, 'Aprobar');
    const r = http.expectOne(`${base}/revision/rebajo/31/aprobar`);
    expect(r.request.body.propuestoEn).toBe('2026-11-02T00:00:00Z');
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/revision`).flush([]);
    expect(botones(el).length).toBeGreaterThanOrEqual(0);
  });

  it('una_rebaja_suelta_enlaza_a_las_rebajas_de_la_persona_sin_mostrar_montos', async () => {
    const { el } = await abrir([rebajo]);
    const a = Array.from(el.querySelectorAll('a')).find((x) => x.getAttribute('href')?.includes('/planillas/personas/3/rebajos'));
    expect(a).toBeTruthy();
    expect(el.textContent).not.toContain('\u20a1');
  });
});
