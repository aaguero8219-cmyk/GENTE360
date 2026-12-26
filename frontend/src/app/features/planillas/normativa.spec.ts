import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { NormativaComponent } from './normativa';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/plataforma/planillas/parametros`;

const base = {
  tipo: 'Tasa', vigenteDesde: '2026-01-01', vigenteHasta: null, norma: 'Ley 17', propuestoEn: '2026-01-01T00:00:00Z',
  resueltoPor: null, resueltoEn: null,
};
const propia = { ...base, id: 1, codigo: 'CCSS_SEM_OBRERO', valor: { tasa: '0.0550' }, estado: 'Propuesto', propuestoPor: 5 };
const ajena = { ...base, id: 2, codigo: 'CCSS_IVM_OBRERO', valor: { tasa: '0.0433' }, estado: 'Propuesto', propuestoPor: 9 };
const aprobada = { ...base, id: 3, codigo: 'BP_OBRERO', valor: { tasa: '0.01' }, estado: 'Aprobado', propuestoPor: 9, resueltoPor: 5 };

describe('Normativa nacional de planillas (plataforma)', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(lista: unknown[] = [propia, ajena, aprobada]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '5', role: 'admin_plataforma' }));
    const f = TestBed.createComponent(NormativaComponent);
    await f.whenStable();
    http.expectOne(url).flush(lista);
    await esperar(f);
    return f;
  }

  it('el_boton_de_aprobar_no_aparece_en_una_propuesta_propia', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const etiquetas = botones(el).map((b) => b.getAttribute('aria-label') ?? '');
    expect(etiquetas).toContain('Aprobar CCSS_IVM_OBRERO');
    expect(etiquetas).not.toContain('Aprobar CCSS_SEM_OBRERO');
    expect(etiquetas).not.toContain('Rechazar CCSS_SEM_OBRERO');
    expect(el.textContent).toContain('Propuesta propia');
  });

  it('las_tasas_se_muestran_como_porcentaje', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('4.33 %');
    expect(el.textContent).toContain('5.5 %');
    expect(el.textContent).toContain('1 %');
  });

  it('el_estado_se_comunica_con_texto', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Propuesto');
    expect(el.textContent).toContain('Aprobado');
  });

  it('aprobar_una_propuesta_ajena_emite_el_POST', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    botones(el).find((b) => b.getAttribute('aria-label') === 'Aprobar CCSS_IVM_OBRERO')!.click();
    const r = http.expectOne(`${url}/2/aprobar`);
    expect(r.request.method).toBe('POST');
    r.flush({ ...ajena, estado: 'Aprobado' });
    await esperar(f);
    http.expectOne(url).flush([propia, aprobada]);
    await esperar(f);
  });

  it('la_tasa_se_envia_como_texto_exacto', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'pp-codigo', 'CCSS_IVM_OBRERO');
    llenar(el, 'pp-tipo', 'Tasa');
    await esperar(f);
    llenar(el, 'pp-tasa', '4.33');
    llenar(el, 'pp-desde', '2026-01-01');
    llenar(el, 'pp-norma', 'Reglamento IVM');
    pulsar(el, 'Proponer');
    const r = http.expectOne(url);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({
      codigo: 'CCSS_IVM_OBRERO', tipo: 'Tasa', valor: { tasa: '0.0433' }, vigenteDesde: '2026-01-01', vigenteHasta: null, norma: 'Reglamento IVM',
    });
    r.flush({ ...ajena });
    await esperar(f);
    http.expectOne(url).flush([ajena]);
    await esperar(f);
  });

  it('una_respuesta_409_muestra_el_motivo_y_conserva_lo_escrito', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'pp-codigo', 'CCSS_IVM_OBRERO');
    llenar(el, 'pp-tipo', 'Tasa');
    await esperar(f);
    llenar(el, 'pp-tasa', '4.33');
    llenar(el, 'pp-desde', '2026-01-01');
    llenar(el, 'pp-norma', 'Reglamento IVM');
    pulsar(el, 'Proponer');
    http.expectOne(url).flush({ mensaje: 'Ya existe una propuesta pendiente o aprobada de ese c\u00f3digo con la misma fecha de inicio.' },
      { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Ya existe una propuesta pendiente');
    expect(el.querySelector<HTMLInputElement>('#pp-codigo')!.value).toBe('CCSS_IVM_OBRERO');
    expect(el.querySelector<HTMLInputElement>('#pp-tasa')!.value).toBe('4.33');
    expect(el.querySelector<HTMLInputElement>('#pp-norma')!.value).toBe('Reglamento IVM');
  });

  it('una_tasa_mal_escrita_no_se_envia_y_el_error_queda_vinculado_al_campo', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'pp-codigo', 'CCSS_IVM_OBRERO');
    llenar(el, 'pp-tipo', 'Tasa');
    await esperar(f);
    llenar(el, 'pp-tasa', '4,33');
    llenar(el, 'pp-desde', '2026-01-01');
    llenar(el, 'pp-norma', 'Reglamento IVM');
    pulsar(el, 'Proponer');
    http.expectNone(url);
    await esperar(f);
    const tasa = el.querySelector<HTMLInputElement>('#pp-tasa')!;
    expect(tasa.getAttribute('aria-invalid')).toBe('true');
    const id = tasa.getAttribute('aria-describedby')!;
    expect(el.querySelector('#' + id)?.textContent).toContain('punto decimal');
  });

  it('importar_envia_la_lista_y_muestra_el_resultado', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    const lista = [{ codigo: 'BP_OBRERO', tipo: 'Tasa', valor: { tasa: '0.01' }, vigenteDesde: '2026-01-01', vigenteHasta: null, norma: 'Ley 7983' }];
    llenar(el, 'nn-importar', JSON.stringify(lista));
    pulsar(el, 'Importar');
    const r = http.expectOne(`${url}/importar`);
    expect(r.request.body).toEqual(lista);
    r.flush({ creados: 1, omitidos: 0 });
    await esperar(f);
    http.expectOne(url).flush([]);
    await esperar(f);
    expect(el.textContent).toContain('Creados: 1');
  });
});
