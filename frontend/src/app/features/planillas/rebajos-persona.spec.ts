import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { RebajosPersonaComponent } from './rebajos-persona';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const base = `${environment.apiBase}/planillas`;
const concepto = (id: number, codigo: string, clase: string) => ({ id, codigo, nombre: codigo, naturaleza: 'Rebajo', origen: 'General', claseRebajo: clase, versiones: [], vigente: null });
const rebajo = (o: object = {}) => ({
  id: 31, conceptoId: 1, codigoConcepto: 'PENSION', clase: 'PensionAlimentaria', forma: 'MontoFijo', monto: '50000.00', tasa: null, saldoInicial: null,
  beneficiarioNombre: 'Hijo', beneficiarioIdentificacion: '9-0001', referencia: 'EXP-1', recibidoEn: '2026-11-01', respaldo: 'Oficio 1', vigenteDesde: '2026-12-01',
  vigenteHasta: null, estado: 'Aprobado', propuestoPor: 8, propuestoEn: '2026-11-02T00:00:00Z', motivoRechazo: null, loteId: null, ...o,
});

describe('Rebajas de la persona', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { snapshot: { paramMap: new Map([['id', '3']]) } } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(lista: unknown[], permisos = ['planilla.ver', 'planilla.calcular']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(RebajosPersonaComponent);
    await f.whenStable();
    http.expectOne(`${base}/personas/3`).flush({ id: 3, nombre: 'Ana Mora', identificacion: '1', puesto: null, plaza: null, esquemaSugerido: null, perfiles: [], cuentas: [], creditos: [] });
    http.expectOne(`${base}/personas/3/rebajos`).flush(lista);
    await esperar(f);
    return { f, el: f.nativeElement as HTMLElement };
  }

  async function formulario(f: { whenStable(): Promise<unknown> }, el: HTMLElement) {
    pulsar(el, 'Proponer rebaja');
    http.expectOne(`${base}/conceptos`).flush([concepto(1, 'PENSION', 'PensionAlimentaria'), concepto(2, 'EMBARGO', 'Embargo'), concepto(3, 'COOP', 'Voluntario')]);
    await esperar(f);
  }

  it('lista_las_rebajas_con_su_valor_y_ofrece_cerrar_solo_la_aprobada_abierta', async () => {
    const { el } = await abrir([rebajo(), rebajo({ id: 32, estado: 'Propuesto' }), rebajo({ id: 33, vigenteHasta: '2027-01-01' })]);
    expect(el.textContent).toContain('\u20a150\u00a0000,00');
    expect(botones(el).filter((b) => b.textContent?.includes('Cerrar vigencia')).length).toBe(1);
  });

  it('sin_calcular_no_se_propone_ni_se_cierra', async () => {
    const { el } = await abrir([rebajo()], ['planilla.ver']);
    expect(botones(el).some((b) => b.textContent?.includes('Proponer'))).toBe(false);
    expect(botones(el).some((b) => b.textContent?.includes('Cerrar'))).toBe(false);
  });

  it('la_pension_exige_la_referencia_y_no_envia_sin_ella', async () => {
    const { f, el } = await abrir([]);
    await formulario(f, el);
    llenar(el, 'rb-concepto', '1');
    llenar(el, 'rb-forma', 'MontoFijo');
    await esperar(f);
    llenar(el, 'rb-monto', '50000.00');
    llenar(el, 'rb-ben-nombre', 'Hijo');
    llenar(el, 'rb-ben-ident', '9-0001');
    llenar(el, 'rb-recibido', '2026-11-01');
    llenar(el, 'rb-desde', '2026-12-01');
    llenar(el, 'rb-respaldo', 'Oficio 1');
    pulsar(el, 'Proponer');
    await esperar(f);
    http.expectNone(`${base}/personas/3/rebajos`);
    expect(el.textContent).toContain('es obligatorio en pensiones y embargos');
  });

  it('la_forma_valida_su_dato_y_la_parte_embargable_solo_va_en_embargos', async () => {
    const { f, el } = await abrir([]);
    await formulario(f, el);
    llenar(el, 'rb-concepto', '1');
    await esperar(f);
    const opciones = [...el.querySelectorAll<HTMLOptionElement>('#rb-forma option')].map((o) => o.value);
    expect(opciones).not.toContain('ParteEmbargable');
    llenar(el, 'rb-concepto', '2');
    await esperar(f);
    expect([...el.querySelectorAll<HTMLOptionElement>('#rb-forma option')].map((o) => o.value)).toContain('ParteEmbargable');
    llenar(el, 'rb-forma', 'Porcentaje');
    await esperar(f);
    llenar(el, 'rb-tasa', '150');
    pulsar(el, 'Proponer');
    await esperar(f);
    http.expectNone(`${base}/personas/3/rebajos`);
    expect(el.textContent).toContain('porcentaje mayor que cero');
  });

  it('un_porcentaje_se_envia_como_tasa_decimal_exacta', async () => {
    const { f, el } = await abrir([]);
    await formulario(f, el);
    llenar(el, 'rb-concepto', '3');
    llenar(el, 'rb-forma', 'Porcentaje');
    await esperar(f);
    llenar(el, 'rb-tasa', '5.5');
    llenar(el, 'rb-ben-nombre', 'Cooperativa');
    llenar(el, 'rb-ben-ident', '3-101');
    llenar(el, 'rb-recibido', '2026-11-01');
    llenar(el, 'rb-desde', '2026-12-01');
    llenar(el, 'rb-respaldo', 'Autorizacion firmada');
    pulsar(el, 'Proponer');
    const r = http.expectOne(`${base}/personas/3/rebajos`);
    expect(r.request.body).toEqual({
      conceptoId: 3, forma: 'Porcentaje', monto: null, tasa: '0.055', saldoInicial: null, beneficiarioNombre: 'Cooperativa', beneficiarioIdentificacion: '3-101',
      referencia: null, recibidoEn: '2026-11-01', respaldo: 'Autorizacion firmada', vigenteDesde: '2026-12-01', vigenteHasta: null,
    });
    r.flush(rebajo({ id: 40, estado: 'Propuesto' }));
    await esperar(f);
    http.expectOne(`${base}/personas/3/rebajos`).flush([]);
  });

  it('un_concepto_sin_version_aprobada_se_informa_y_conserva_lo_escrito', async () => {
    const { f, el } = await abrir([]);
    await formulario(f, el);
    llenar(el, 'rb-concepto', '3');
    llenar(el, 'rb-forma', 'MontoFijo');
    await esperar(f);
    llenar(el, 'rb-monto', '1000');
    llenar(el, 'rb-ben-nombre', 'Coop');
    llenar(el, 'rb-ben-ident', '3-1');
    llenar(el, 'rb-recibido', '2026-11-01');
    llenar(el, 'rb-desde', '2026-12-01');
    llenar(el, 'rb-respaldo', 'Doc');
    pulsar(el, 'Proponer');
    http.expectOne(`${base}/personas/3/rebajos`).flush({ codigo: 'concepto_sin_version_aprobada', mensaje: 'El concepto no tiene una versi\u00f3n aprobada vigente en esa fecha.' }, { status: 422, statusText: 'Unprocessable' });
    await esperar(f);
    expect(el.querySelector('[role=alert]')?.textContent).toContain('versi\u00f3n aprobada');
    expect((el.querySelector('#rb-ben-nombre') as HTMLInputElement).value).toBe('Coop');
  });

  it('cerrar_la_vigencia_envia_la_fecha_y_valida_que_sea_posterior', async () => {
    const { f, el } = await abrir([rebajo()]);
    pulsar(el, 'Cerrar vigencia');
    await esperar(f);
    llenar(el, 'rb-cierre', '2026-12-01');
    pulsar(el, 'Confirmar cierre');
    await esperar(f);
    http.expectNone(`${base}/rebajos/31/cerrar`);
    llenar(el, 'rb-cierre', '2027-02-01');
    pulsar(el, 'Confirmar cierre');
    const r = http.expectOne(`${base}/rebajos/31/cerrar`);
    expect(r.request.body).toEqual({ hasta: '2027-02-01' });
    r.flush(rebajo({ vigenteHasta: '2027-02-01' }));
    await esperar(f);
    http.expectOne(`${base}/personas/3/rebajos`).flush([]);
  });
});
