import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { NovedadesComponent } from './novedades';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const base = `${environment.apiBase}/planillas`;
const url = `${base}/novedades`;
const recibida = { id: 1, personaId: 3, persona: 'Ana Mora', origen: 'Nombramiento', origenId: 'N-1', version: 1, tipo: 'Ingreso', fechaRige: '2026-12-01',
  detalle: {}, conceptoId: null, monto: null, cantidad: null, estado: 'Recibida', mensaje: null, registradoPor: null };
const manual = { ...recibida, id: 2, personaId: 4, persona: 'Beto Alfaro', origen: 'Manual', origenId: 'M-2', tipo: 'PagoManual', conceptoId: 5,
  monto: '1000.00', estado: 'Propuesta', registradoPor: 9 };
const propia = { ...manual, id: 3, registradoPor: 7 };
const todo = ['planilla.ver', 'planilla.calcular', 'planilla.revisar'];

describe('Novedades de planilla', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(lista: unknown[], permisos = todo) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(NovedadesComponent);
    await f.whenStable();
    http.expectOne(url).flush(lista);
    await esperar(f);
    return f;
  }
  const etiquetas = (el: HTMLElement) => botones(el).map((b) => b.getAttribute('aria-label') ?? '');

  it('una_novedad_recibida_no_ofrece_anular_ni_resolver', async () => {
    const f = await abrir([recibida, manual]);
    const e = etiquetas(f.nativeElement as HTMLElement);
    expect(e).not.toContain('Anular novedad 1');
    expect(e).not.toContain('Aprobar novedad 1');
    expect(e).toContain('Anular novedad 2');
    expect(e).toContain('Aprobar novedad 2');
  });

  it('no_se_aprueba_la_novedad_propia', async () => {
    const f = await abrir([propia]);
    const e = etiquetas(f.nativeElement as HTMLElement);
    expect(e).not.toContain('Aprobar novedad 3');
    expect(e).not.toContain('Rechazar novedad 3');
    expect(e).toContain('Anular novedad 3');
    expect((f.nativeElement as HTMLElement).textContent).toContain('otra persona');
  });

  it('registrar_sin_monto_ni_cantidad_no_envia', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Registrar novedad');
    http.expectOne(`${base}/personas?q=&pagina=1`).flush({ total: 1, pagina: 1, personas: [{ id: 4, nombre: 'Beto Alfaro', identificacion: '1', esquema: null, tieneCuenta: true, creditos: 0, pendientes: 0 }] });
    http.expectOne(`${base}/conceptos`).flush([{ id: 5, codigo: 'BONO', nombre: 'Bono', naturaleza: 'Pago', origen: 'General', versiones: [], vigente: null }]);
    await esperar(f);
    llenar(el, 'nv-persona', '4');
    llenar(el, 'nv-concepto', '5');
    llenar(el, 'nv-fecha', '2026-12-15');
    llenar(el, 'nv-motivo', 'Pago extraordinario');
    pulsar(el, 'Guardar novedad');
    http.expectNone(url);
    await esperar(f);
    expect(el.querySelector('#nv-monto')!.getAttribute('aria-invalid')).toBe('true');
    expect(el.textContent).toContain('monto o la cantidad');
  });

  it('registrar_envia_el_monto_como_texto', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Registrar novedad');
    http.expectOne(`${base}/personas?q=&pagina=1`).flush({ total: 1, pagina: 1, personas: [{ id: 4, nombre: 'Beto Alfaro', identificacion: '1', esquema: null, tieneCuenta: true, creditos: 0, pendientes: 0 }] });
    http.expectOne(`${base}/conceptos`).flush([{ id: 5, codigo: 'BONO', nombre: 'Bono', naturaleza: 'Pago', origen: 'General', versiones: [], vigente: null }]);
    await esperar(f);
    llenar(el, 'nv-persona', '4');
    llenar(el, 'nv-concepto', '5');
    llenar(el, 'nv-fecha', '2026-12-15');
    llenar(el, 'nv-monto', '1500.50');
    llenar(el, 'nv-motivo', 'Pago extraordinario');
    pulsar(el, 'Guardar novedad');
    const r = http.expectOne(url);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ personaId: 4, conceptoId: 5, fechaRige: '2026-12-15', monto: '1500.50', motivo: 'Pago extraordinario' });
    r.flush(manual);
    await esperar(f);
    http.expectOne(url).flush([manual]);
    await esperar(f);
  });

  it('filtrar_por_estado_consulta_con_el_filtro', async () => {
    const f = await abrir([recibida]);
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'nv-f-estado', 'Propuesta');
    pulsar(el, 'Filtrar');
    http.expectOne(`${url}?estado=Propuesta`).flush([manual]);
    await esperar(f);
    expect(el.textContent).toContain('Beto Alfaro');
  });

  it('sin_calcular_no_hay_registrar_ni_sincronizar', async () => {
    const f = await abrir([manual], ['planilla.ver']);
    const el = f.nativeElement as HTMLElement;
    expect(botones(el).some((b) => (b.textContent ?? '').includes('Registrar novedad') || (b.textContent ?? '').includes('Sincronizar'))).toBe(false);
  });

  it('no_dice_pagar_en_ningun_texto', async () => {
    const f = await abrir([recibida, manual, propia]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Registrar novedad');
    http.expectOne(`${base}/personas?q=&pagina=1`).flush({ total: 0, pagina: 1, personas: [] });
    http.expectOne(`${base}/conceptos`).flush([]);
    await esperar(f);
    expect(el.textContent).not.toMatch(/pagar/i);
  });
});
