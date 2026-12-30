import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ValoresPlusModalComponent } from './valores-plus-modal';
import { ColumnaValor, EstructuraSalarialPuesto, PlusDetalle, ValorPuesto } from './manual-puestos.service';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';

const baseMp = `${environment.apiBase}/manual-puestos`;
const basePl = `${environment.apiBase}/planillas`;

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const valor = (o: Partial<ValorPuesto>): ValorPuesto => ({
  id: 31, columnaId: 5, columna: 'Tope', columnaRetirada: false, modo: 'Monto', numero: '18000.0000', texto: null,
  vigenteDesde: '2026-01-01', vigenteHasta: null, registradoPor: 3, registradoEn: '2026-01-01T10:00:00Z', cerradoPor: null, cerradoEn: null, ...o,
});
const col = (o: Partial<ColumnaValor>): ColumnaValor => ({ columnaId: 5, nombre: 'Tope', tipoDato: 'MontoOPorcentaje', orden: 1, vigente: null, ...o });
const detalle = (columnas: ColumnaValor[] | null, historial: ValorPuesto[] | null = []): EstructuraSalarialPuesto => {
  const p: PlusDetalle = { plusId: 7, codigo: 'ANUALIDAD', nombre: 'Anualidad', tipo: 'Monetario', estado: 'Calculado', montoFijo: null, montoPorUnidad: null, asignadoDesde: '2025-01-01', columnas, historial };
  return { veMontos: true, puesto: { plazaId: 1, puesto: 'P-1', estadoBase: 'Disponible', esquema: 'Compuesto', base: '1.00', totalFijo: null, pluses: [] }, pluses: [p] };
};

describe('ValoresPlusModal', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function esperar(f: { whenStable(): Promise<unknown> }) {
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
  }

  async function abrir(d: EstructuraSalarialPuesto) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos: ['planilla.configurar'] }));
    const f = TestBed.createComponent(ValoresPlusModalComponent);
    f.componentRef.setInput('plazaId', 1);
    f.componentRef.setInput('plusId', 7);
    f.componentRef.setInput('puesto', 'P-1');
    const guardado = vi.fn();
    f.componentInstance.guardado.subscribe(guardado);
    await f.whenStable();
    http.expectOne(`${baseMp}/puestos/1/estructura-salarial`).flush(d);
    await esperar(f);
    return { f, guardado };
  }

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const boton = (e: HTMLElement, texto: string) => [...e.querySelectorAll('button')].find((b) => (b.textContent ?? '').includes(texto));
  const poner = (e: HTMLElement, sel: string, v: string) => {
    const x = e.querySelector<HTMLInputElement | HTMLSelectElement>(sel)!;
    x.value = v;
    x.dispatchEvent(new Event(x.tagName === 'SELECT' ? 'change' : 'input'));
  };

  it('captura_por_tipo_de_dato_y_envia_un_put', async () => {
    const { f, guardado } = await abrir(detalle([col({})]));
    poner(el(f), '#vp-modo-5', 'Porcentaje');
    poner(el(f), '#vp-num-5', '65');
    poner(el(f), '#vp-desde', '2027-01-01');
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    await esperar(f);
    const r = http.expectOne(`${basePl}/puestos/1/pluses/7/valores`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ vigenteDesde: '2027-01-01', valores: [{ columnaId: 5, modo: 'Porcentaje', numero: '65' }] });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    expect(guardado).toHaveBeenCalled();
  });

  it('solo_envia_las_columnas_que_cambiaron', async () => {
    const { f } = await abrir(detalle([
      col({ columnaId: 5, nombre: 'Monto', tipoDato: 'Monetario', vigente: valor({ columnaId: 5, numero: '18000.0000', modo: null }) }),
      col({ columnaId: 6, nombre: 'Detalle', tipoDato: 'Texto', orden: 2, vigente: valor({ id: 32, columnaId: 6, numero: null, modo: null, texto: 'abc' }) }),
    ]));
    expect((el(f).querySelector('#vp-num-5') as HTMLInputElement).value).toBe('18000');
    poner(el(f), '#vp-txt-6', 'xyz');
    poner(el(f), '#vp-desde', '2027-01-01');
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    await esperar(f);
    const r = http.expectOne(`${basePl}/puestos/1/pluses/7/valores`);
    expect(r.request.body).toEqual({ vigenteDesde: '2027-01-01', valores: [{ columnaId: 6, texto: 'xyz' }] });
    r.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('sin_cambios_no_llama_al_api', async () => {
    const { f, guardado } = await abrir(detalle([col({ tipoDato: 'Monetario', vigente: valor({ modo: null, numero: '65.0000' }) })]));
    boton(el(f), 'Guardar')!.click();
    await esperar(f);
    http.expectNone(`${basePl}/puestos/1/pluses/7/valores`);
    expect(el(f).textContent).toContain('No hay cambios que guardar.');
    expect(guardado).not.toHaveBeenCalled();
  });

  it('muestra_el_mensaje_del_400', async () => {
    const { f, guardado } = await abrir(detalle([col({ tipoDato: 'Monetario' })]));
    poner(el(f), '#vp-num-5', '12');
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    await esperar(f);
    http.expectOne(`${basePl}/puestos/1/pluses/7/valores`).flush({ codigo: 'fecha_invalida', mensaje: 'X' }, { status: 400, statusText: 'Bad Request' });
    await esperar(f);
    expect(el(f).querySelector('[role="alert"]')!.textContent).toContain('X');
    expect((el(f).querySelector('#vp-num-5') as HTMLInputElement).value).toBe('12');
    expect(guardado).not.toHaveBeenCalled();
  });

  it('cerrar_un_valor_envia_post', async () => {
    const { f } = await abrir(detalle([col({ tipoDato: 'Monetario' })], [valor({ id: 31, vigenteDesde: '2026-01-01' })]));
    boton(el(f), 'Cerrar')!.click();
    await esperar(f);
    expect(el(f).textContent).toContain('\u00daltimo d\u00eda que rige');
    poner(el(f), '#vp-hasta-31', '2027-02-28');
    await esperar(f);
    boton(el(f), 'Confirmar')!.click();
    await esperar(f);
    const r = http.expectOne(`${basePl}/puestos/1/pluses/7/valores/31/cerrar`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ hasta: '2027-03-01' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
  });

  it('un_valor_que_aun_no_rige_se_anula_con_su_propio_inicio', async () => {
    const { f } = await abrir(detalle([col({ tipoDato: 'Monetario' })], [valor({ id: 40, vigenteDesde: '2999-01-01' })]));
    expect(boton(el(f), 'Cerrar')).toBeUndefined();
    boton(el(f), 'Anular')!.click();
    await esperar(f);
    const r = http.expectOne(`${basePl}/puestos/1/pluses/7/valores/40/cerrar`);
    expect(r.request.body).toEqual({ hasta: '2999-01-01' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
  });

  it('historial_muestra_rigio_hasta_el_dia_anterior_y_anulado', async () => {
    // Un cierre que ya rigio (pasado) y uno anulado (aunque sea futuro): ninguno tiene accion.
    const { f } = await abrir(detalle([col({ tipoDato: 'Monetario' })], [
      valor({ id: 1, vigenteDesde: '2025-01-01', vigenteHasta: '2025-03-01' }),
      valor({ id: 2, vigenteDesde: '2999-01-01', vigenteHasta: '2999-01-01' }),
    ]));
    const t = el(f).textContent!;
    expect(t).toContain('2025-02-28');
    expect(t).toContain('Anulado');
    expect(boton(el(f), 'Cerrar')).toBeUndefined();
    expect(boton(el(f), 'Anular')).toBeUndefined();
    expect(boton(el(f), 'Corregir cierre')).toBeUndefined();
  });

  it('un_cierre_futuro_muestra_corregir_cierre_y_envia_el_dia_siguiente', async () => {
    const { f } = await abrir(detalle([col({ tipoDato: 'Monetario' })], [
      valor({ id: 50, vigenteDesde: '2026-01-01', vigenteHasta: '2999-01-01' }),
    ]));
    expect(el(f).textContent).toContain('2998-12-31');
    boton(el(f), 'Corregir cierre')!.click();
    await esperar(f);
    // Posponer no se envia.
    poner(el(f), '#vp-hasta-50', '2999-06-30');
    await esperar(f);
    boton(el(f), 'Confirmar')!.click();
    await esperar(f);
    http.expectNone(`${basePl}/puestos/1/pluses/7/valores/50/cerrar`);
    expect(el(f).querySelector('[role="alert"]')!.textContent).toContain('2998-12-31');

    poner(el(f), '#vp-hasta-50', '2998-01-31');
    await esperar(f);
    boton(el(f), 'Confirmar')!.click();
    await esperar(f);
    const r = http.expectOne(`${basePl}/puestos/1/pluses/7/valores/50/cerrar`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ hasta: '2998-02-01' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
  });

  it('un_400_muestra_los_errores_por_columna', async () => {
    const { f } = await abrir(detalle([
      col({ columnaId: 5, nombre: 'Tope', tipoDato: 'Monetario' }),
      col({ columnaId: 6, nombre: 'Porcentaje base', tipoDato: 'MontoOPorcentaje', orden: 2 }),
    ]));
    expect(el(f).textContent).toContain('Use punto decimal, sin separador de miles.');
    expect(el(f).textContent).toContain('Un campo que deje en blanco no se cambia.');
    poner(el(f), '#vp-num-6', '150');
    poner(el(f), '#vp-num-5', '1,5');
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    await esperar(f);
    const r = http.expectOne(`${basePl}/puestos/1/pluses/7/valores`);
    // Se envian en el orden de las columnas: [0] = Tope, [1] = Porcentaje base.
    expect(r.request.body.valores.map((x: { columnaId: number }) => x.columnaId)).toEqual([5, 6]);
    r.flush({
      codigo: 'valor_invalido', mensaje: 'Hay valores que no corresponden al tipo de dato de su columna.',
      errores: { 'valores[0]': ['Indique un monto mayor que cero.'], 'valores[1]': ['Un porcentaje de hasta 100.'], vigenteDesde: ['Fecha mala.'] },
    }, { status: 400, statusText: 'Bad Request' });
    await esperar(f);
    const t = el(f).querySelector('[role="alert"]')!.textContent!;
    expect(t).toContain('Hay valores que no corresponden al tipo de dato de su columna.');
    expect(t).toContain('Tope: Indique un monto mayor que cero.');
    expect(t).toContain('Porcentaje base: Un porcentaje de hasta 100.');
    expect(t).toContain('Fecha mala.');
  });

  it('el_texto_admite_200_caracteres_y_el_historial_formatea_numeros', async () => {
    const { f } = await abrir(detalle([col({ tipoDato: 'Monetario' }), col({ columnaId: 6, nombre: 'Detalle', tipoDato: 'Texto', orden: 2 })], [
      valor({ id: 1, modo: null, numero: '40000.0000', vigenteDesde: '2025-01-01' }),
      valor({ id: 2, columnaId: 9, columna: 'Tasa', modo: 'Porcentaje', numero: '65.5000', vigenteDesde: '2025-01-01' }),
    ]));
    expect(el(f).querySelector('#vp-txt-6')!.getAttribute('maxlength')).toBe('200');
    const t = el(f).textContent!;
    expect(t).toContain('\u20a1\u00a040\u00a0000,00');
    expect(t).toContain('65.5 %');
    expect(t).not.toContain('40000.0000');
  });

  it('muestra_el_historial', async () => {
    const { f } = await abrir(detalle([col({ tipoDato: 'Monetario' })], [
      valor({ id: 1, columna: 'Tope' }),
      valor({ id: 2, columna: 'Vieja', columnaRetirada: true, vigenteHasta: '2026-01-01', vigenteDesde: '2025-01-01' }),
    ]));
    const t = el(f).textContent!;
    expect(t).toContain('Tope');
    expect(t).toContain('Vieja');
    expect(t).toContain('Columna retirada');
  });

  it('plus_sin_estructura_muestra_aviso', async () => {
    const { f } = await abrir(detalle([]));
    expect(el(f).textContent).toContain('El plus no tiene columnas en su estructura.');
    expect(boton(el(f), 'Guardar')).toBeUndefined();
  });
});
