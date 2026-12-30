import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { PrecalculoComponent } from './precalculo';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const base = `${environment.apiBase}/planillas`;
const periodo = { id: 4, anio: 2026, numero: 12, frecuencia: 'Mensual', desde: '2026-12-01', hasta: '2026-12-31', corteNovedades: '2026-12-20', fechaAdelanto: null, fechaPago: '2026-12-29', estado: 'Abierto' };
const corrida = (o: object = {}) => ({
  id: 9, periodoId: 4, estado: 'Terminada', total: 2, listas: 2, versionMotor: 'v1', solicitadaPor: 7, solicitadaEn: '2026-12-30T10:00:00Z', iniciadaEn: null, terminadaEn: null,
  anuladaPor: null, anuladaEn: null, intentos: 1, codigoError: null, mensajeError: null, proximoIntentoEn: null, ...o,
});
const fila = (id: number, o: object = {}) => ({
  id, personaId: id, nombre: `Persona ${id}`, identificacion: `1-000${id}`, bruto: '1000000.00', rebajasLey: '105000.00', otrasRebajas: '50000.00', neto: '845000.00',
  cargasPatronales: '260000.00', conError: false, codigoError: null, mensajeError: null, requiereRevision: false, alertas: [], ...o,
});
const pagina = (c: object, filas: object[], extra: object = {}) => ({
  corrida: c, pagina: 1, tamanoPagina: 50, totalFiltrado: filas.length, ...extra,
  totales: { personas: 2, conError: 0, requierenRevision: 1, bruto: '2000000.00', cargasPersona: '0.00', renta: '0.00', rebajasLey: '210000.00', otrasRebajas: '100000.00', neto: '1690000.00', cargasPatronales: '520000.00' },
  resultados: filas,
});

describe('Precalculo de planilla', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(corridas: object[], resultados: object | null, permisos = ['planilla.ver', 'planilla.calcular']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(PrecalculoComponent);
    await f.whenStable();
    http.expectOne(`${base}/periodos`).flush([periodo]);
    await esperar(f);
    http.expectOne(`${base}/corridas?periodoId=4`).flush(corridas);
    await esperar(f);
    if (resultados) { http.expectOne(`${base}/corridas/${(corridas[0] as { id: number }).id}/resultados?pagina=1`).flush(resultados); await esperar(f); }
    return { f, el: f.nativeElement as HTMLElement };
  }

  it('muestra_el_avance_de_una_corrida_en_proceso_y_las_cifras_con_formato', async () => {
    const c = corrida({ estado: 'EnProceso', total: 10, listas: 4 });
    const { el } = await abrir([c], pagina(c, [fila(1)]));
    expect(el.textContent).toContain('4 de 10 personas');
    expect(el.querySelector('progress')).not.toBeNull();
    expect(el.textContent).toContain('\u20a11\u00a0000\u00a0000,00');
  });

  it('la_tabla_muestra_bruto_rebajas_neto_y_alertas_y_destaca_las_que_requieren_revision', async () => {
    const c = corrida();
    const { el } = await abrir([c], pagina(c, [fila(1), fila(2, { requiereRevision: true, alertas: [{ codigo: 'neto_bajo', mensaje: 'El neto es bajo.' }] })]));
    const filas = [...el.querySelectorAll('tbody tr')].filter((t) => t.textContent?.includes('Persona'));
    expect(filas[1].classList.contains('rev')).toBe(true);
    expect(filas[0].classList.contains('rev')).toBe(false);
    expect(filas[1].textContent).toContain('El neto es bajo.');
    expect(el.textContent).toContain('Rebajas de ley');
    expect(el.textContent).toContain('Otras rebajas');
  });

  it('filtrar_por_alerta_pide_solo_ese_codigo', async () => {
    const c = corrida();
    const { f, el } = await abrir([c], pagina(c, [fila(2, { requiereRevision: true, alertas: [{ codigo: 'neto_bajo', mensaje: 'El neto es bajo.' }] })]));
    llenar(el, 'pc-alerta', 'neto_bajo');
    http.expectOne(`${base}/corridas/9/resultados?pagina=1&alerta=neto_bajo`).flush(pagina(c, [fila(2)]));
    await esperar(f);
  });

  it('lanzar_exige_calcular_y_nunca_ofrece_pagar', async () => {
    const c = corrida();
    const sin = await abrir([c], pagina(c, [fila(1)]), ['planilla.ver']);
    expect(botones(sin.el).some((b) => b.textContent?.includes('Lanzar'))).toBe(false);
    expect(botones(sin.el).some((b) => /pagar/i.test(b.textContent ?? ''))).toBe(false);
  });

  it('lanzar_crea_la_corrida_y_la_muestra', async () => {
    const { f, el } = await abrir([], null);
    expect(botones(el).some((b) => /pagar/i.test(b.textContent ?? ''))).toBe(false);
    pulsar(el, 'Lanzar');
    const r = http.expectOne(`${base}/corridas`);
    expect(r.request.body).toEqual({ periodoId: 4 });
    const nueva = corrida({ id: 12, estado: 'Pendiente', listas: 0 });
    r.flush(nueva, { status: 202, statusText: 'Accepted' });
    await esperar(f);
    http.expectOne(`${base}/corridas?periodoId=4`).flush([nueva]);
    await esperar(f);
    http.expectOne(`${base}/corridas/12/resultados?pagina=1`).flush(pagina(nueva, []));
    await esperar(f);
    expect(el.textContent).toContain('Pendiente');
  });

  it('una_corrida_en_curso_se_informa_con_el_mensaje_del_servidor', async () => {
    const { f, el } = await abrir([], null);
    pulsar(el, 'Lanzar');
    http.expectOne(`${base}/corridas`).flush({ codigo: 'corrida_en_curso', mensaje: 'El periodo ya tiene una corrida pendiente o en proceso.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role=alert]')?.textContent).toContain('ya tiene una corrida');
  });

  async function iniciar(corridas: object[], permisos = ['planilla.ver', 'planilla.calcular']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(PrecalculoComponent);
    await f.whenStable();
    http.expectOne(`${base}/periodos`).flush([periodo]);
    await esperar(f);
    http.expectOne(`${base}/corridas?periodoId=4`).flush(corridas);
    await esperar(f);
    return { f, el: f.nativeElement as HTMLElement };
  }

  it('destruido_con_una_consulta_en_vuelo_no_vuelve_a_programar_ni_a_consultar', async () => {
    const c = corrida({ estado: 'EnProceso', total: 10, listas: 4 });
    const { f } = await iniciar([c]);
    const pendiente = http.expectOne(`${base}/corridas/9/resultados?pagina=1`);
    const espia = vi.spyOn(globalThis, 'setTimeout');
    f.destroy();
    pendiente.flush(pagina(c, [fila(1)]));
    await new Promise((r) => setTimeout(r));
    expect(espia.mock.calls.some((a) => a[1] === 3000)).toBe(false);
    espia.mockRestore();
  });

  it('la_respuesta_de_una_seleccion_anterior_se_descarta', async () => {
    const a = corrida({ id: 9 });
    const b = corrida({ id: 10 });
    const { f, el } = await iniciar([a, b]);
    const primera = http.expectOne(`${base}/corridas/9/resultados?pagina=1`);
    await esperar(f);
    botones(el).find((b) => b.getAttribute('aria-label') === 'Ver resultados de la corrida 10')!.click();
    const segunda = http.expectOne(`${base}/corridas/10/resultados?pagina=1`);
    segunda.flush(pagina(b, [fila(2)]));
    await esperar(f);
    primera.flush(pagina(a, [fila(1)]));
    await esperar(f);
    expect(el.textContent).toContain('Persona 2');
    expect(el.textContent).not.toContain('Persona 1');
  });

  it('un_refresco_fallido_se_reintenta_y_el_error_se_limpia_al_tener_exito', async () => {
    const c = corrida({ estado: 'EnProceso', total: 10, listas: 4 });
    const tareas: (() => void)[] = [];
    const original = globalThis.setTimeout;
    const espia = vi.spyOn(globalThis, 'setTimeout').mockImplementation(((fn: () => void, ms?: number, ...a: unknown[]) => {
      if (ms !== undefined && ms >= 3000) { tareas.push(fn); return 0 as unknown as ReturnType<typeof setTimeout>; }
      return original(fn, ms, ...a);
    }) as typeof setTimeout);
    try {
      const { f, el } = await iniciar([c]);
      http.expectOne(`${base}/corridas/9/resultados?pagina=1`).flush(pagina(c, [fila(1)]));
      await esperar(f);
      expect(tareas.length).toBe(1);
      tareas.shift()!();
      http.expectOne(`${base}/corridas/9/resultados?pagina=1`).flush({}, { status: 500, statusText: 'Error' });
      await esperar(f);
      expect(el.querySelector('[role=alert]')).not.toBeNull();
      expect(tareas.length).toBe(1);
      tareas.shift()!();
      http.expectOne(`${base}/corridas/9/resultados?pagina=1`).flush(pagina(c, [fila(1)]));
      await esperar(f);
      expect(el.querySelector('[role=alert]')).toBeNull();
    } finally {
      espia.mockRestore();
    }
  });

  it('la_lista_de_corridas_de_un_periodo_anterior_se_descarta', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos: ['planilla.ver'] }));
    const f = TestBed.createComponent(PrecalculoComponent);
    await f.whenStable();
    http.expectOne(`${base}/periodos`).flush([{ ...periodo, id: 3, numero: 11 }, periodo]);
    await esperar(f);
    await esperar(f);
    const vieja = http.expectOne(`${base}/corridas?periodoId=3`);
    llenar(f.nativeElement as HTMLElement, 'pc-periodo', '4');
    const nueva = corrida({ id: 20, periodoId: 4 });
    http.expectOne(`${base}/corridas?periodoId=4`).flush([nueva]);
    await esperar(f);
    http.expectOne(`${base}/corridas/20/resultados?pagina=1`).flush(pagina(nueva, [fila(2)]));
    await esperar(f);
    vieja.flush([corrida({ id: 19, periodoId: 3 })]);
    await esperar(f);
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Persona 2');
    expect(botones(el).some((b) => b.getAttribute('aria-label') === 'Ver resultados de la corrida 19')).toBe(false);
  });
});
