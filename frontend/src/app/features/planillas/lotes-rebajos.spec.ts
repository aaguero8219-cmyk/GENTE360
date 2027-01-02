import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { LotesRebajosComponent } from './lotes-rebajos';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const base = `${environment.apiBase}/planillas`;
const lote = (o: object = {}) => ({
  id: 12, nombreArchivo: 'rebajas.csv', filasLeidas: 3, filasValidas: 2, filasError: 1, estado: 'Cargado', cargadoPor: 8, cargadoEn: '2026-12-30T10:00:00Z',
  resueltoPor: null, resueltoEn: null, motivoRechazo: null, errores: [{ fila: 4, columna: 'identificacion', mensaje: 'persona_no_encontrada' }], ...o,
});

const fila = (o: object = {}) => ({
  id: 51, conceptoId: 3, codigoConcepto: 'PENSION', clase: 'PensionAlimentaria', forma: 'MontoFijo', monto: '123456.78', tasa: null, saldoInicial: null,
  beneficiarioNombre: 'Luisa Rojas', beneficiarioIdentificacion: '1-2222-3333', referencia: 'EXP-77', recibidoEn: '2027-01-01', respaldo: 'Lote', vigenteDesde: '2027-01-01',
  vigenteHasta: null, estado: 'Propuesto', propuestoPor: 8, propuestoEn: '2026-12-30T10:00:00Z', motivoRechazo: null, loteId: 12,
  personaId: 3, persona: 'Ana Mora', personaIdentificacion: '1-0101-0101', ...o,
});

describe('Rebajas por archivo', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: new Map([['lote', '12']]) } } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(l: object, permisos: string[], sub = '7', filas: object[] = [fila()]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub, institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(LotesRebajosComponent);
    await f.whenStable();
    http.expectOne(`${base}/rebajos/lotes/12`).flush(l);
    await esperar(f);
    http.expectOne(`${base}/rebajos/lotes/12/rebajos`).flush(filas);
    await esperar(f);
    return { f, el: f.nativeElement as HTMLElement };
  }
  const todo = ['planilla.ver', 'planilla.calcular', 'planilla.revisar'];

  it('muestra_los_errores_por_fila_con_texto_claro_y_sin_montos', async () => {
    const { el } = await abrir(lote(), todo);
    expect(el.textContent).toContain('4');
    expect(el.textContent).toContain('No hay una persona con esa identificaci\u00f3n.');
    expect(el.textContent).toContain('1 con error');
  });

  it('aprobar_y_rechazar_se_ocultan_a_quien_cargo_el_lote', async () => {
    const { el } = await abrir(lote({ cargadoPor: 7 }), todo, '7');
    expect(botones(el).some((b) => b.textContent?.includes('Aprobar lote'))).toBe(false);
    expect(botones(el).some((b) => b.textContent?.includes('Rechazar lote'))).toBe(false);
    expect(el.textContent).toContain('otra persona');
  });

  it('aprobar_exige_el_permiso_revisar', async () => {
    const { el } = await abrir(lote(), ['planilla.ver', 'planilla.calcular']);
    expect(botones(el).some((b) => b.textContent?.includes('Aprobar lote'))).toBe(false);
  });

  it('otra_persona_aprueba_el_lote_completo', async () => {
    const { f, el } = await abrir(lote(), todo);
    pulsar(el, 'Aprobar lote');
    http.expectOne(`${base}/revision/rebajos/lotes/12/aprobar`).flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/rebajos/lotes/12`).flush(lote({ estado: 'Aprobado' }));
    await esperar(f);
    http.expectOne(`${base}/rebajos/lotes/12/rebajos`).flush([fila({ estado: 'Aprobado' })]);
    await esperar(f);
    expect(el.textContent).toContain('Aprobado');
  });

  it('rechazar_exige_motivo', async () => {
    const { f, el } = await abrir(lote(), todo);
    pulsar(el, 'Rechazar lote');
    await esperar(f);
    pulsar(el, 'Confirmar rechazo');
    await esperar(f);
    http.expectNone(`${base}/revision/rebajos/lotes/12/rechazar`);
    llenar(el, 'lr-motivo', 'Datos viejos');
    pulsar(el, 'Confirmar rechazo');
    const r = http.expectOne(`${base}/revision/rebajos/lotes/12/rechazar`);
    expect(r.request.body).toEqual({ motivo: 'Datos viejos' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/rebajos/lotes/12`).flush(lote({ estado: 'Rechazado', motivoRechazo: 'Datos viejos' }));
    await esperar(f);
    http.expectOne(`${base}/rebajos/lotes/12/rebajos`).flush([fila({ estado: 'Rechazado' })]);
  });

  it('un_lote_sobre_datos_propios_muestra_el_motivo_del_servidor', async () => {
    const { f, el } = await abrir(lote(), todo);
    pulsar(el, 'Aprobar lote');
    http.expectOne(`${base}/revision/rebajos/lotes/12/aprobar`).flush({ codigo: 'datos_propios', mensaje: 'Debe resolverlo otra persona: el lote incluye rebajas sobre sus propios datos.' }, { status: 403, statusText: 'Forbidden' });
    await esperar(f);
    expect(el.querySelector('[role=alert]')?.textContent).toContain('propios datos');
  });

  it('cargar_un_archivo_lo_envia_como_multipart_y_muestra_el_resultado', async () => {
    const { f, el } = await abrir(lote(), todo);
    const archivo = new File(['a,b'], 'nuevo.csv', { type: 'text/csv' });
    const input = el.querySelector<HTMLInputElement>('#lr-archivo')!;
    Object.defineProperty(input, 'files', { value: { item: () => archivo, length: 1 } });
    input.dispatchEvent(new Event('change'));
    pulsar(el, 'Cargar lote');
    const r = http.expectOne(`${base}/rebajos/lotes`);
    expect(r.request.body instanceof FormData).toBe(true);
    expect((r.request.body as FormData).get('archivo')).toBeTruthy();
    r.flush(lote({ id: 13, nombreArchivo: 'nuevo.csv', filasError: 0, errores: [] }), { status: 201, statusText: 'Created' });
    await esperar(f);
    http.expectOne(`${base}/rebajos/lotes/13/rebajos`).flush([]);
    await esperar(f);
    expect(el.textContent).toContain('nuevo.csv');
  });

  it('un_archivo_ilegible_muestra_el_mensaje_del_servidor', async () => {
    const { f, el } = await abrir(lote(), todo);
    const input = el.querySelector<HTMLInputElement>('#lr-archivo')!;
    Object.defineProperty(input, 'files', { value: { item: () => new File(['x'], 'x.xlsx'), length: 1 } });
    input.dispatchEvent(new Event('change'));
    pulsar(el, 'Cargar lote');
    http.expectOne(`${base}/rebajos/lotes`).flush({ codigo: 'archivo_ilegible', mensaje: 'No se pudo leer el archivo.' }, { status: 400, statusText: 'Bad Request' });
    await esperar(f);
    expect(el.querySelector('[role=alert]')?.textContent).toContain('No se pudo leer el archivo.');
  });

  it('un_formato_no_soportado_415_muestra_su_mensaje', async () => {
    const { f, el } = await abrir(lote(), todo);
    const input = el.querySelector<HTMLInputElement>('#lr-archivo')!;
    Object.defineProperty(input, 'files', { value: { item: () => new File(['x'], 'x.pdf'), length: 1 } });
    input.dispatchEvent(new Event('change'));
    pulsar(el, 'Cargar lote');
    http.expectOne(`${base}/rebajos/lotes`).flush({ codigo: 'formato_no_soportado', mensaje: 'Use un archivo CSV o XLSX.' }, { status: 415, statusText: 'Unsupported' });
    await esperar(f);
    expect(el.querySelector('[role=alert]')?.textContent).toContain('CSV o XLSX');
  });

  it('lista_las_rebajas_del_lote_con_persona_monto_y_beneficiario', async () => {
    const { el } = await abrir(lote(), todo, '7', [fila(), fila({ id: 52, codigoConcepto: 'COOP', clase: 'Voluntario', forma: 'Porcentaje', monto: null, tasa: '0.10', referencia: null })]);
    const tabla = el.querySelector('#lr-rebajas')!;
    expect(tabla).toBeTruthy();
    expect(tabla.querySelectorAll('tbody tr').length).toBe(2);
    expect(tabla.textContent).toContain('Ana Mora');
    expect(tabla.textContent).toContain('1-0101-0101');
    expect(tabla.textContent).toContain('PENSION');
    expect(tabla.textContent).toContain('456,78');
    expect(tabla.textContent).toContain('Luisa Rojas');
    expect(tabla.textContent).toContain('1-2222-3333');
    expect(tabla.textContent).toContain('EXP-77');
    expect(tabla.textContent).toContain('10');
  });

  it('un_lote_sin_filas_validas_lo_dice', async () => {
    const { el } = await abrir(lote({ filasValidas: 0 }), todo, '7', []);
    expect(el.querySelector('#lr-rebajas')).toBeNull();
    expect(el.textContent).toContain('no trae rebajas v');
  });
});
