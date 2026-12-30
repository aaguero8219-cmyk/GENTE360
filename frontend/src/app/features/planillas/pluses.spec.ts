import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { PlusesComponent } from './pluses';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/pluses`;

const antiguedad = {
  id: 1, codigo: 'ANUALIDAD', descripcion: 'Anualidad por antig\u00fcedad', tipo: 'Anios', activo: true,
  columnas: [{ id: 5, nombre: 'Monto por a\u00f1o', tipoDato: 'Monetario', orden: 1 }],
  concepto: null, estadoPago: 'SinConcepto',
};
const sinEstructura = { id: 2, codigo: 'CARRERA', descripcion: 'Carrera profesional', tipo: 'Puntos', activo: false, columnas: [], concepto: null, estadoPago: 'SinConcepto' };
const urlConceptos = `${environment.apiBase}/planillas/conceptos`;
const concepto = (id: number, codigo: string, mas = {}) =>
  ({ id, codigo, nombre: codigo, naturaleza: 'Pago', origen: 'General', versiones: [], vigente: {}, ...mas });

describe('Pluses salariales', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(lista: unknown[], permisos = ['planilla.ver', 'planilla.configurar']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(PlusesComponent);
    await f.whenStable();
    http.expectOne(url).flush(lista);
    await esperar(f);
    return f;
  }

  it('renderiza_la_lista_de_pluses_del_api', async () => {
    const f = await abrir([antiguedad, sinEstructura]);
    const el = f.nativeElement as HTMLElement;
    const filas = [...el.querySelectorAll('tbody tr')].map((r) => r.textContent ?? '');
    expect(filas.length).toBe(2);
    expect(filas[0]).toContain('ANUALIDAD');
    expect(filas[0]).toContain('A\u00f1os');
    expect(filas[0]).toContain('Activo');
    expect(filas[1]).toContain('CARRERA');
    expect(filas[1]).toContain('Puntos');
    expect(filas[1]).toContain('Inactivo');
  });

  it('el_alta_exige_seleccionar_un_tipo', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Nuevo plus');
    await esperar(f);
    llenar(el, 'pl-codigo', 'BONO_X');
    llenar(el, 'pl-descripcion', 'Bono de prueba');
    pulsar(el, 'Crear plus');
    http.expectNone(url);
    await esperar(f);
    expect(el.querySelector('#pl-tipo-err')?.textContent).toContain('tipo');
    // La opcion del select sigue las etiquetas pedidas.
    const opciones = [...el.querySelectorAll('#pl-tipo option')].map((o) => o.textContent?.trim());
    expect(opciones).toEqual(expect.arrayContaining(['A\u00f1os', 'Cantidad', 'Puntos']));
    // Con el tipo elegido el alta viaja al api.
    llenar(el, 'pl-tipo', 'Cantidad');
    pulsar(el, 'Crear plus');
    const req = http.expectOne(url);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ codigo: 'BONO_X', descripcion: 'Bono de prueba', tipo: 'Cantidad' });
    req.flush({ ...sinEstructura, id: 3, codigo: 'BONO_X', tipo: 'Cantidad' }, { status: 201, statusText: 'Created' });
    await esperar(f);
    http.expectOne(url).flush([]);
    await esperar(f);
  });

  it('el_editor_de_estructura_no_deja_guardar_con_una_columna_sin_nombre', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Estructura');
    await esperar(f);
    pulsar(el, 'Agregar columna');
    await esperar(f);
    llenar(el, 'es-tipo-1', 'Texto');
    pulsar(el, 'Guardar estructura');
    http.expectNone(`${url}/1/estructura`);
    await esperar(f);
    const aviso = el.querySelector('[role="alert"]')?.textContent ?? '';
    expect(aviso).toContain('Columna 2');
    expect(aviso).toContain('nombre');
  });

  it('el_editor_de_estructura_no_deja_guardar_con_una_columna_sin_tipo_de_dato', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Estructura');
    await esperar(f);
    pulsar(el, 'Agregar columna');
    pulsar(el, 'Agregar columna');
    await esperar(f);
    llenar(el, 'es-nombre-1', 'Porcentaje');
    // La columna 3 no tiene nombre ni tipo: el mensaje enumera todo lo pendiente.
    pulsar(el, 'Guardar estructura');
    http.expectNone(`${url}/1/estructura`);
    await esperar(f);
    const aviso = el.querySelector('[role="alert"]')?.textContent ?? '';
    expect(aviso).toContain('Columna 2');
    expect(aviso).toContain('tipo de dato');
    expect(aviso).toContain('Columna 3');
    expect(aviso).toContain('nombre');
  });

  it('guardar_envia_la_lista_completa_de_columnas_al_api', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Estructura');
    await esperar(f);
    pulsar(el, 'Agregar columna');
    await esperar(f);
    llenar(el, 'es-nombre-1', 'Tope');
    llenar(el, 'es-tipo-1', 'MontoOPorcentaje');
    pulsar(el, 'Guardar estructura');
    const req = http.expectOne(`${url}/1/estructura`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({
      columnas: [{ id: 5, nombre: 'Monto por a\u00f1o', tipoDato: 'Monetario' }, { nombre: 'Tope', tipoDato: 'MontoOPorcentaje' }],
    });
    req.flush({ ...antiguedad, columnas: [] });
    await esperar(f);
    http.expectOne(url).flush([antiguedad]);
    await esperar(f);
  });

  it('una_columna_guardada_no_deja_cambiar_el_tipo_de_dato', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Estructura');
    await esperar(f);
    expect((el.querySelector('#es-tipo-0') as HTMLSelectElement).disabled).toBe(true);
    pulsar(el, 'Agregar columna');
    await esperar(f);
    expect((el.querySelector('#es-tipo-1') as HTMLSelectElement).disabled).toBe(false);
  });

  it('mover_una_columna_conserva_su_id', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Estructura');
    await esperar(f);
    pulsar(el, 'Agregar columna');
    await esperar(f);
    llenar(el, 'es-nombre-1', 'Tope');
    llenar(el, 'es-tipo-1', 'MontoOPorcentaje');
    (el.querySelector('[aria-label="Bajar columna 1"]') as HTMLButtonElement).click();
    await esperar(f);
    pulsar(el, 'Guardar estructura');
    const req = http.expectOne(`${url}/1/estructura`);
    expect(req.request.body).toEqual({
      columnas: [{ nombre: 'Tope', tipoDato: 'MontoOPorcentaje' }, { id: 5, nombre: 'Monto por a\u00f1o', tipoDato: 'Monetario' }],
    });
    req.flush({ ...antiguedad, columnas: [] });
    await esperar(f);
    http.expectOne(url).flush([antiguedad]);
    await esperar(f);
  });

  it('editar_envia_put_sin_codigo_y_el_titulo_muestra_el_codigo', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Editar');
    await esperar(f);
    expect(el.querySelector('.form-sec')?.textContent).toContain('Editar plus ANUALIDAD');
    expect(el.querySelector('#pl-codigo')).toBeNull();
    llenar(el, 'pl-descripcion', 'Anualidad corregida');
    llenar(el, 'pl-tipo', 'Cantidad');
    pulsar(el, 'Guardar plus');
    const req = http.expectOne(`${url}/1`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ descripcion: 'Anualidad corregida', tipo: 'Cantidad', activo: true });
    expect('codigo' in req.request.body).toBe(false);
    req.flush({ ...antiguedad, descripcion: 'Anualidad corregida', tipo: 'Cantidad' });
    await esperar(f);
    http.expectOne(url).flush([antiguedad]);
    await esperar(f);
  });

  it('guardar_una_estructura_vacia_envia_columnas_vacias', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Estructura');
    await esperar(f);
    pulsar(el, 'Quitar');
    await esperar(f);
    pulsar(el, 'Guardar estructura');
    const req = http.expectOne(`${url}/1/estructura`);
    expect(req.request.body).toEqual({ columnas: [] });
    req.flush({ ...antiguedad, columnas: [] });
    await esperar(f);
    http.expectOne(url).flush([{ ...antiguedad, columnas: [] }]);
    await esperar(f);
  });

  it('un_409_al_crear_muestra_el_mensaje_del_servidor', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Nuevo plus');
    await esperar(f);
    llenar(el, 'pl-codigo', 'ANUALIDAD');
    llenar(el, 'pl-descripcion', 'Repetido');
    llenar(el, 'pl-tipo', 'Anios');
    pulsar(el, 'Crear plus');
    http.expectOne(url).flush({ mensaje: 'Ya existe un plus con ese c\u00f3digo en la instituci\u00f3n.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('form [role="alert"]')?.textContent).toContain('Ya existe un plus con ese c\u00f3digo');
    // Lo escrito se conserva.
    expect((el.querySelector('#pl-codigo') as HTMLInputElement).value).toBe('ANUALIDAD');
  });

  it('un_error_de_carga_desaparece_tras_una_recarga_exitosa', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos: ['planilla.ver', 'planilla.configurar'] }));
    const f = TestBed.createComponent(PlusesComponent);
    await f.whenStable();
    http.expectOne(url).flush({}, { status: 500, statusText: 'Server Error' });
    await esperar(f);
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('.nota.n-er')).not.toBeNull();

    pulsar(el, 'Nuevo plus');
    await esperar(f);
    llenar(el, 'pl-codigo', 'BONO_X');
    llenar(el, 'pl-descripcion', 'Bono');
    llenar(el, 'pl-tipo', 'Cantidad');
    pulsar(el, 'Crear plus');
    http.expectOne(url).flush({ ...sinEstructura, id: 3, codigo: 'BONO_X' }, { status: 201, statusText: 'Created' });
    await esperar(f);
    http.expectOne(url).flush([antiguedad]);
    await esperar(f);
    expect(el.querySelector('.nota.n-er')).toBeNull();
  });

  it('corregir_una_columna_pendiente_quita_el_aviso_de_pendientes', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Estructura');
    await esperar(f);
    pulsar(el, 'Agregar columna');
    await esperar(f);
    pulsar(el, 'Guardar estructura');
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Columna 2');
    llenar(el, 'es-nombre-1', 'Tope');
    await esperar(f);
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });

  it('la_lista_dice_con_que_concepto_se_paga_cada_plus', async () => {
    const f = await abrir([
      { ...antiguedad, concepto: { id: 9, codigo: 'ANUAL_PAGO', nombre: 'Anualidad', vigente: true }, estadoPago: 'Listo' }, sinEstructura]);
    const filas = [...(f.nativeElement as HTMLElement).querySelectorAll('tbody tr')].map((r) => r.textContent ?? '');
    expect(filas[0]).toContain('ANUAL_PAGO');
    expect(filas[0]).toContain('Listo para pagar');
    expect(filas[1]).toContain('no se paga');
  });

  it('elegir_concepto_solo_ofrece_pagos_generales_y_lo_guarda', async () => {
    const f = await abrir([antiguedad]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Concepto');
    http.expectOne(urlConceptos).flush([
      concepto(9, 'ANUAL_PAGO'), concepto(10, 'CARRERA', { origen: 'CarreraProfesional' }), concepto(11, 'EMBARGO', { naturaleza: 'Rebajo' }),
      concepto(12, 'NUEVO', { vigente: null }),
    ]);
    await esperar(f);
    const opciones = [...el.querySelectorAll<HTMLOptionElement>('#vi-concepto option')];
    expect(opciones.map((o) => o.value)).toEqual(['', '9', '12']);
    expect(opciones[2].textContent).toContain('sin aprobar');
    pulsar(el, 'Guardar concepto');
    http.expectNone(`${url}/1/concepto`);
    await esperar(f);
    expect(el.querySelector('#vi-err')?.textContent).toContain('Elija');
    llenar(el, 'vi-concepto', '9');
    pulsar(el, 'Guardar concepto');
    const r = http.expectOne(`${url}/1/concepto`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ conceptoId: 9 });
    r.flush(antiguedad);
    await esperar(f);
    http.expectOne(url).flush([antiguedad]);
    await esperar(f);
    expect(el.querySelector('#vi-concepto')).toBeNull();
  });

  it('quitar_el_concepto_avisa_que_el_plus_no_se_pagara', async () => {
    const f = await abrir([{ ...antiguedad, tipo: 'Puntos', concepto: { id: 9, codigo: 'X', nombre: 'X', vigente: true }, estadoPago: 'Listo' }]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Concepto');
    http.expectOne(urlConceptos).flush([concepto(9, 'X')]);
    await esperar(f);
    expect(el.textContent).toContain('llegan a planilla desde su propio m\u00f3dulo');
    pulsar(el, 'Quitar concepto');
    const r = http.expectOne(`${url}/1/concepto`);
    expect(r.request.method).toBe('DELETE');
    r.flush(antiguedad);
    await esperar(f);
    http.expectOne(url).flush([antiguedad]);
    await esperar(f);
    expect(el.querySelector('[role="status"]')?.textContent).toContain('no se pagar\u00e1');
  });

  it('con_solo_planilla_ver_la_pantalla_es_de_consulta', async () => {
    const f = await abrir([antiguedad], ['planilla.ver']);
    const el = f.nativeElement as HTMLElement;
    const botones = () => [...el.querySelectorAll('button')].map((b) => (b.textContent ?? '').trim());
    expect(el.textContent).toContain('Consulta solamente');
    expect(el.querySelector('tbody tr')?.textContent).toContain('ANUALIDAD');
    expect(botones()).not.toContain('Nuevo plus');
    expect(botones()).not.toContain('Editar');
    expect(botones()).not.toContain('Concepto');
    pulsar(el, 'Estructura');
    await esperar(f);
    const nombre = el.querySelector('#es-nombre-0') as HTMLInputElement;
    expect(nombre.value).toBe('Monto por a\u00f1o');
    expect(nombre.disabled).toBe(true);
    expect((el.querySelector('#es-tipo-0') as HTMLSelectElement).disabled).toBe(true);
    expect(botones()).not.toContain('Guardar estructura');
    expect(botones()).not.toContain('Agregar columna');
    expect(botones()).toContain('Cerrar');
  });
});
