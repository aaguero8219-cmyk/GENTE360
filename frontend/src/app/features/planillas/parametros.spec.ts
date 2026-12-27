import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ParametrosComponent } from './parametros';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/parametros`;

const base = {
  vigenteDesde: '2026-01-01', vigenteHasta: null, norma: 'Acuerdo de Junta', propuestoEn: '2026-01-01T00:00:00Z',
  resueltoPor: null, resueltoEn: null, requiereRevision: false,
};
const propia = { ...base, id: 1, codigo: 'ASOC_SOLIDARISTA', tipo: 'Tasa', valor: { tasa: '0.05' }, estado: 'Propuesto', propuestoPor: 7 };
const ajena = { ...base, id: 2, codigo: 'POLIZA_RT', tipo: 'Monto', valor: { monto: '1720.00' }, estado: 'Propuesto', propuestoPor: 8 };
const revisar = { ...base, id: 3, codigo: 'CCSS_SEM_OBRERO', tipo: 'Tasa', valor: { tasa: '0.0550' }, estado: 'Aprobado', propuestoPor: 8, requiereRevision: true };

const vigentesHoy = [
  { codigo: 'CCSS_IVM_OBRERO', tipo: 'Tasa', valor: { tasa: '0.0433' }, origen: 'Nacional', vigenteDesde: '2026-01-01', vigenteHasta: null,
    norma: 'Reglamento IVM', requiereRevision: false },
  { codigo: 'CCSS_SEM_OBRERO', tipo: 'Tasa', valor: { tasa: '0.0550' }, origen: 'Institucion', vigenteDesde: '2026-01-01', vigenteHasta: '2027-01-01',
    norma: 'Acuerdo de Junta', requiereRevision: true },
];

const todo = ['planilla.ver', 'planilla.configurar', 'planilla.revisar'];

describe('Parametros de planilla de la institucion', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  /** Responde la carga (en paralelo): excepciones y valores vigentes. */
  function responder(lista: unknown[], vigentes: unknown[] = vigentesHoy) {
    http.expectOne((r) => r.method === 'GET' && r.urlWithParams === url).flush(lista);
    http.expectOne(`${url}/vigentes`).flush(vigentes);
  }

  async function abrir(permisos = todo, lista: unknown[] = [propia, ajena, revisar]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(ParametrosComponent);
    await f.whenStable();
    responder(lista);
    await esperar(f);
    return f;
  }

  it('el_boton_de_aprobar_no_aparece_en_una_propuesta_propia', async () => {
    const f = await abrir();
    const etiquetas = botones(f.nativeElement).map((b) => b.getAttribute('aria-label') ?? '');
    expect(etiquetas).toContain('Aprobar POLIZA_RT');
    expect(etiquetas).not.toContain('Aprobar ASOC_SOLIDARISTA');
  });

  it('sin_planilla_revisar_no_se_ofrece_aprobar', async () => {
    const f = await abrir(['planilla.ver', 'planilla.configurar']);
    const etiquetas = botones(f.nativeElement).map((b) => b.getAttribute('aria-label') ?? '');
    expect(etiquetas).not.toContain('Aprobar POLIZA_RT');
  });

  it('sin_planilla_configurar_no_hay_formulario_de_propuesta', async () => {
    const f = await abrir(['planilla.ver']);
    expect((f.nativeElement as HTMLElement).querySelector('#pp-codigo')).toBeNull();
  });

  it('muestra_tasas_en_porcentaje_montos_origen_y_revision_en_texto', async () => {
    const f = await abrir();
    const t = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(t).toContain('5 %');
    expect(t).toContain('5.5 %');
    expect(t).toContain('1720.00');
    expect(t).toContain('Instituci\u00f3n');
    expect(t).toContain('Requiere revisi\u00f3n');
  });

  it('un_monto_se_envia_como_texto_exacto', async () => {
    const f = await abrir(todo, []);
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'pp-codigo', 'POLIZA_RT');
    llenar(el, 'pp-tipo', 'Monto');
    await esperar(f);
    llenar(el, 'pp-monto', '1720.50');
    llenar(el, 'pp-desde', '2026-02-01');
    llenar(el, 'pp-norma', 'Contrato INS');
    pulsar(el, 'Proponer');
    const r = http.expectOne(url);
    expect(r.request.body.valor).toEqual({ monto: '1720.50' });
    r.flush({ ...ajena });
    await esperar(f);
    responder([]);
    await esperar(f);
  });

  it('una_respuesta_409_al_aprobar_muestra_el_motivo', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    botones(el).find((b) => b.getAttribute('aria-label') === 'Aprobar POLIZA_RT')!.click();
    http.expectOne(`${url}/2/aprobar`).flush({ mensaje: 'La propuesta ya fue resuelta.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('La propuesta ya fue resuelta.');
  });

  it('muestra_el_valor_vigente_con_su_origen_en_texto', async () => {
    const f = await abrir();
    const filas = [...(f.nativeElement as HTMLElement).querySelectorAll('tr.vig')].map((tr) => tr.textContent ?? '');
    expect(filas.length).toBe(2);
    expect(filas[0]).toContain('CCSS_IVM_OBRERO');
    expect(filas[0]).toContain('4.33 %');
    expect(filas[0]).toContain('Nacional');
    expect(filas[0]).toContain('Reglamento IVM');
    expect(filas[0]).toContain('Al d\u00eda');
    expect(filas[1]).toContain('5.5 %');
    expect(filas[1]).toContain('Instituci\u00f3n');
    expect(filas[1]).toContain('2026-01-01 \u2013 2027-01-01');
    expect(filas[1]).toContain('Requiere revisi\u00f3n');
  });

  it('consultar_otra_fecha_pide_los_vigentes_de_esa_fecha', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'pa-fecha', '2025-06-30');
    pulsar(el, 'Consultar');
    http.expectOne(`${url}/vigentes?fecha=2025-06-30`).flush([]);
    await esperar(f);
    expect(el.querySelectorAll('tr.vig').length).toBe(0);
    expect(el.textContent).toContain('No hay par\u00e1metros vigentes en esa fecha.');
  });
});
