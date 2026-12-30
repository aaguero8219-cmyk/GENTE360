import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { ResultadoPersonaComponent } from './resultado-persona';
import { esperar, jwt } from './planillas.testing';

const base = `${environment.apiBase}/planillas`;
const linea = (orden: number, clase: string, descripcion: string, monto: string, o: object = {}) => ({
  orden, clase, origen: 'x', descripcion, base: null, cantidad: null, tasa: null, monto, montoSolicitado: null, explicacion: `Explicacion de ${descripcion}`,
  cotiza: true, gravaRenta: true, sumaAguinaldo: true, sumaSalarioEscolar: true, diferencia: null, ...o,
});
const detalle = (o: object = {}) => ({
  id: 5, corridaId: 9, estadoCorrida: 'Terminada', periodoId: 4, personaId: 3, nombre: 'Ana Mora', identificacion: '1-0003', bruto: '1000000.00', cargasPersona: '105000.00',
  renta: '10000.00', otrasRebajas: '30000.00', neto: '855000.00', cargasPatronales: '260000.00', conError: false, codigoError: null, mensajeError: null,
  requiereRevision: false, alertas: [], corridaAnteriorId: null, lineasRetiradas: [],
  grupos: [
    { clase: 'Pago', total: '1000000.00', lineas: [linea(1, 'Pago', 'Salario base', '1000000.00', { base: '1000000.00' })] },
    { clase: 'CargaPersona', total: '105000.00', lineas: [linea(2, 'CargaPersona', 'CCSS SEM', '55000.00', { tasa: '0.055' })] },
    { clase: 'Renta', total: '10000.00', lineas: [linea(3, 'Renta', 'Impuesto de renta', '10000.00')] },
    { clase: 'Rebajo', total: '30000.00', lineas: [linea(4, 'Rebajo', 'Pension', '30000.00', { montoSolicitado: '50000.00' })] },
    { clase: 'CargaPatronal', total: '260000.00', lineas: [linea(5, 'CargaPatronal', 'CCSS patronal', '260000.00')] },
  ],
  ...o,
});

describe('Resultado explicado de una persona', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { snapshot: { paramMap: new Map([['id', '5']]) } } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(d: object) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos: ['planilla.ver'] }));
    const f = TestBed.createComponent(ResultadoPersonaComponent);
    await f.whenStable();
    http.expectOne(`${base}/resultados/5`).flush(d);
    await esperar(f);
    return f.nativeElement as HTMLElement;
  }

  it('agrupa_las_lineas_y_muestra_la_explicacion_de_cada_una', async () => {
    const el = await abrir(detalle());
    const titulos = [...el.querySelectorAll('.card-h h3')].map((h) => h.textContent?.trim());
    expect(titulos).toEqual(['Pagos', 'Cargas de la persona', 'Renta', 'Rebajas', 'Cargas patronales']);
    expect(el.textContent).toContain('Explicacion de Salario base');
    expect(el.textContent).toContain('5.5 %');
  });

  it('las_rebajas_muestran_lo_solicitado_y_lo_aplicado', async () => {
    const el = await abrir(detalle());
    const heads = [...el.querySelectorAll('table')[4].querySelectorAll('th')].map((t) => t.textContent?.trim());
    expect(heads).toContain('Solicitado');
    expect(heads).toContain('Aplicado');
    expect(el.querySelectorAll('table')[4].textContent).toContain('\u20a150\u00a0000,00');
  });

  it('sin_corrida_anterior_no_hay_columna_de_diferencia', async () => {
    const el = await abrir(detalle());
    expect(el.textContent).not.toContain('Diferencia');
  });

  it('con_corrida_anterior_muestra_la_diferencia_y_las_lineas_retiradas', async () => {
    const d = detalle({ corridaAnteriorId: 8, lineasRetiradas: [linea(9, 'Pago', 'Bono retirado', '5000.00', { diferencia: '-5000.00' })] });
    d.grupos[0].lineas[0] = linea(1, 'Pago', 'Salario base', '1000000.00', { diferencia: '25000.00' });
    const el = await abrir(d);
    expect(el.textContent).toContain('Diferencia');
    expect(el.textContent).toContain('\u20a125\u00a0000,00');
    expect(el.textContent).toContain('Bono retirado');
  });

  it('una_persona_con_error_muestra_el_mensaje', async () => {
    const el = await abrir(detalle({ conError: true, mensajeError: 'Falta un par\u00e1metro legal aprobado para calcular a la persona.', grupos: [] }));
    expect(el.querySelector('[role=alert]')?.textContent).toContain('Falta un par');
  });
});
