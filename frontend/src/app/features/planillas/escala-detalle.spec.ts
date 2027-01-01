import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BehaviorSubject } from 'rxjs';
import { EscalaDetalleComponent, colones } from './escala-detalle';
import { SesionStore } from '@core/auth/sesion.store';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { environment } from '@env/environment';
import { esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/escalas/4`;

const linea = (id: number, codigo: string, profesional: boolean, mas = {}) => ({
  id, categoriaSalarialId: id, codigo, profesional, tipo: 'BaseMasPluses',
  montoBaseAnterior: 100000, montoGlobalAnterior: null, montoBase: 110000, montoGlobal: null, ajustadaAMano: false, ...mas,
});
const escala = (estado: string, mas = {}) => ({
  id: 4, numero: 2, estado, fechaAplicacion: '2027-01-01', aplicaSalarioGlobal: false,
  tipoAumentoProfesional: null, valorAumentoProfesional: null, tipoAumentoNoProfesional: null, valorAumentoNoProfesional: null,
  escalaBaseId: 3, resolucion: null, observacion: null, motivoRechazo: null,
  creadaPor: 8, creadaEn: '2026-12-01T00:00:00Z', enviadaPor: null, enviadaEn: null,
  resueltaPor: null, resueltaEn: null, anuladaPor: null, anuladaEn: null,
  lineas: [linea(1, 'PRO-1', true), linea(2, 'NOP-1', false, { ajustadaAMano: true }), linea(3, 'NOP-2', false)], ...mas,
});

describe('Detalle de escala salarial', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [proveerStepUpDirecto(), provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: '4' })).asObservable() } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(datos: unknown, permisos: string[], sub = '7') {
    TestBed.inject(SesionStore).entrar(jwt({ sub, institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(EscalaDetalleComponent);
    await f.whenStable();
    http.expectOne(url).flush(datos as object);
    await esperar(f);
    return { f, el: f.nativeElement as HTMLElement };
  }

  const textos = (el: HTMLElement) => [...el.querySelectorAll('button')].map((b) => b.textContent!.trim());

  it('formatea_colones', () => {
    expect(colones(1234567.5)).toBe('\u20a11 234 567,50');
    expect(colones(null)).toBe('\u2014');
  });

  it('separa_profesionales_y_no_profesionales', async () => {
    const { el } = await abrir(escala('Aprobada'), ['planilla.revisar']);
    const pro = el.querySelector('#tabla-pro')!.textContent!;
    const no = el.querySelector('#tabla-no')!.textContent!;
    expect(pro).toContain('PRO-1');
    expect(pro).not.toContain('NOP-1');
    expect(no).toContain('NOP-1');
    expect(no).toContain('NOP-2');
    expect(no).not.toContain('PRO-1');
    expect(no).toContain('ajustada');
  });

  it('en_borrador_las_lineas_son_editables_y_se_guardan_como_ajustadas', async () => {
    const { f, el } = await abrir(escala('Borrador'), ['planilla.configurar']);
    llenar(el, 'ln-1-base', '125000');
    await esperar(f);
    (el.querySelector('#ln-1-guardar') as HTMLButtonElement).click();
    const r = http.expectOne(`${url}/lineas/1`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ montoBase: 125000, montoGlobal: null });
    r.flush(escala('Borrador', { lineas: [linea(1, 'PRO-1', true, { montoBase: 125000, ajustadaAMano: true })] }));
    await esperar(f);
    expect(el.querySelector('#tabla-pro')!.textContent).toContain('ajustada');
  });

  it('en_borrador_el_global_de_una_compuesta_es_editable_y_se_envia', async () => {
    const { f, el } = await abrir(escala('Borrador'), ['planilla.configurar']);
    llenar(el, 'ln-1-base', '840000');
    llenar(el, 'ln-1-global', '1050000');
    await esperar(f);
    (el.querySelector('#ln-1-guardar') as HTMLButtonElement).click();
    const r = http.expectOne(`${url}/lineas/1`);
    expect(r.request.body).toEqual({ montoBase: 840000, montoGlobal: 1050000 });
    r.flush(escala('Borrador', { lineas: [linea(1, 'PRO-1', true, { montoBase: 840000, montoGlobal: 1050000, ajustadaAMano: true })] }));
    await esperar(f);
    llenar(el, 'ln-1-global', '');
    await esperar(f);
    (el.querySelector('#ln-1-guardar') as HTMLButtonElement).click();
    const r2 = http.expectOne(`${url}/lineas/1`);
    expect(r2.request.body).toEqual({ montoBase: 840000, montoGlobal: null });
    r2.flush(escala('Borrador'));
    await esperar(f);
  });

  it('la_pestana_de_acciones_solo_en_aprobada', async () => {
    const borrador = await abrir(escala('Borrador'), ['planilla.configurar', 'planilla.ver']);
    const tabs = (el: HTMLElement) => [...el.querySelectorAll('[role="tablist"] [role="tab"]')].map((t) => t.textContent!.trim());
    expect(tabs(borrador.el)).toEqual(['Categor\u00edas']);
    borrador.f.destroy();

    const { f, el } = await abrir(escala('Aprobada'), ['planilla.ver']);
    expect(tabs(el)).toEqual(['Categor\u00edas', 'Acciones de personal']);
    expect(el.querySelector('#tabla-pro')).not.toBeNull();
    pulsar(el, 'Acciones de personal');
    await esperar(f);
    http.expectOne(`${url}/acciones`).flush({
      escalaId: 4, numero: 2, generable: false,
      avance: { generadas: 0, pendientesEnviar: 0, enFirma: 0, pendientesAplicar: 0, aplicadas: 0, anuladas: 0 },
      acciones: [], noGeneradas: [],
    });
    await esperar(f);
    expect(el.querySelector('g360-escala-acciones')).not.toBeNull();
    expect(el.querySelector('#tabla-pro')).toBeNull();
  });

  it('fuera_de_borrador_o_sin_configurar_las_lineas_no_se_editan', async () => {
    const a = await abrir(escala('PorAprobar'), ['planilla.configurar']);
    expect(a.el.querySelector('#ln-1-base')).toBeNull();
  });

  it('enviar_y_anular_solo_con_configurar', async () => {
    const solo = await abrir(escala('Borrador'), ['planilla.revisar']);
    expect(textos(solo.el)).not.toContain('Enviar a aprobaci\u00f3n');
    expect(textos(solo.el)).not.toContain('Anular');
  });

  it('con_configurar_en_borrador_envia', async () => {
    const { f, el } = await abrir(escala('Borrador'), ['planilla.configurar']);
    expect(textos(el)).toContain('Anular');
    pulsar(el, 'Enviar a aprobaci');
    const r = http.expectOne(`${url}/enviar`);
    expect(r.request.method).toBe('POST');
    r.flush(escala('PorAprobar', { enviadaPor: 7 }));
    await esperar(f);
    expect(el.textContent).toContain('Por aprobar');
  });

  it('aprobar_y_rechazar_solo_con_revisar', async () => {
    const { el } = await abrir(escala('PorAprobar', { enviadaPor: 9 }), ['planilla.configurar']);
    expect(textos(el)).not.toContain('Aprobar');
    expect(textos(el)).not.toContain('Rechazar');
  });

  it('no_ofrece_aprobar_si_la_armo_esa_persona', async () => {
    const { el } = await abrir(escala('PorAprobar', { creadaPor: 7, enviadaPor: 9 }), ['planilla.revisar']);
    expect(textos(el)).not.toContain('Aprobar');
    expect(textos(el)).not.toContain('Rechazar');
    expect(el.textContent).toContain('otra persona');
  });

  it('no_ofrece_aprobar_si_la_envio_esa_persona', async () => {
    const { el } = await abrir(escala('PorAprobar', { creadaPor: 8, enviadaPor: 7 }), ['planilla.revisar']);
    expect(textos(el)).not.toContain('Aprobar');
    expect(textos(el)).not.toContain('Rechazar');
  });

  it('aprobar_llama_a_stepup_post_de_la_aprobacion', async () => {
    const { f, el } = await abrir(escala('PorAprobar', { creadaPor: 8, enviadaPor: 9 }), ['planilla.revisar']);
    pulsar(el, 'Aprobar');
    const r = http.expectOne(`${url}/aprobar`);
    expect(r.request.method).toBe('POST');
    r.flush(escala('Aprobada', { creadaPor: 8, enviadaPor: 9 }));
    await esperar(f);
    expect(el.textContent).toContain('Escala aprobada.');
  });

  it('rechazar_pide_motivo', async () => {
    const { f, el } = await abrir(escala('PorAprobar', { creadaPor: 8, enviadaPor: 9 }), ['planilla.revisar']);
    pulsar(el, 'Rechazar');
    await esperar(f);
    pulsar(el, 'Confirmar rechazo');
    http.expectNone(`${url}/rechazar`);
    await esperar(f);
    expect(el.textContent).toContain('Indique el motivo del rechazo.');
    llenar(el, 'es-motivo', 'Montos distintos de la resoluci\u00f3n');
    await esperar(f);
    pulsar(el, 'Confirmar rechazo');
    const r = http.expectOne(`${url}/rechazar`);
    expect(r.request.body).toEqual({ motivo: 'Montos distintos de la resoluci\u00f3n' });
    r.flush(escala('Rechazada', { motivoRechazo: 'Montos distintos de la resoluci\u00f3n' }));
    await esperar(f);
    expect(el.textContent).toContain('Escala rechazada.');
  });

  it('muestra_el_mensaje_de_linea_sin_monto_con_las_categorias', async () => {
    const { f, el } = await abrir(escala('Borrador'), ['planilla.configurar']);
    pulsar(el, 'Enviar a aprobaci');
    http.expectOne(`${url}/enviar`).flush(
      { codigo: 'linea_sin_monto', mensaje: 'Faltan montos en las categor\u00edas: NOP-2, PRO-1. Corr\u00edjalos antes de continuar.' },
      { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('NOP-2, PRO-1');
  });

  it('editar_datos_en_borrador_envia_el_PUT_con_el_cuerpo_editado', async () => {
    const { f, el } = await abrir(escala('Borrador'), ['planilla.configurar']);
    pulsar(el, 'Editar datos');
    await esperar(f);
    llenar(el, 'es-fecha', '2027-03-01');
    llenar(el, 'es-tipo-prof', 'Porcentaje');
    llenar(el, 'es-val-prof', '4');
    await esperar(f);
    pulsar(el, 'Guardar datos');
    const r = http.expectOne(url);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({
      fechaAplicacion: '2027-03-01', aplicaSalarioGlobal: false, tipoProfesional: 'Porcentaje', valorProfesional: 4,
      tipoNoProfesional: null, valorNoProfesional: null, resolucion: null, observacion: null,
    });
    r.flush(escala('Borrador', { fechaAplicacion: '2027-03-01' }));
    await esperar(f);
    expect(el.querySelector('#es-fecha')).toBeNull();
  });
});
