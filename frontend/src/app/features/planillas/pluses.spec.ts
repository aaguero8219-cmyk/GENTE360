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
};
const sinEstructura = { id: 2, codigo: 'CARRERA', descripcion: 'Carrera profesional', tipo: 'Puntos', activo: false, columnas: [] };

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
      columnas: [{ nombre: 'Monto por a\u00f1o', tipoDato: 'Monetario' }, { nombre: 'Tope', tipoDato: 'MontoOPorcentaje' }],
    });
    req.flush({ ...antiguedad, columnas: [] });
    await esperar(f);
    http.expectOne(url).flush([antiguedad]);
    await esperar(f);
  });
});
