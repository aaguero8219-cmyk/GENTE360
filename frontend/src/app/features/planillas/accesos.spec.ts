import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AccesosPlanillaComponent } from './accesos';
import { SesionStore } from '@core/auth/sesion.store';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { environment } from '@env/environment';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/accesos-reservados/planilla`;

const pendientes = [
  { usuarioId: 20, nombre: 'Ana Mora', correo: 'ana@x.cr', recurso: 'planilla', accion: 'ver', rol: 'Planillas' },
  { usuarioId: 7, nombre: 'Yo Mismo', correo: 'yo@x.cr', recurso: 'planilla', accion: 'ver', rol: 'Planillas' },
  { usuarioId: 21, nombre: 'Luis Rojas', correo: 'luis@x.cr', recurso: 'planilla', accion: 'calcular', rol: 'Planillas', claveTemporal: true },
];
const registrados = [
  { usuarioId: 22, nombre: 'Eva Sol', correo: 'eva@x.cr', recurso: 'planilla', accion: 'ver', estado: 'Confirmado',
    confirmadoPor: 7, confirmadoEn: '2026-12-01T00:00:00Z', motivoSuspension: null },
  { usuarioId: 23, nombre: 'Leo Paz', correo: 'leo@x.cr', recurso: 'planilla', accion: 'ver', estado: 'Suspendido',
    confirmadoPor: 7, confirmadoEn: '2026-12-01T00:00:00Z', motivoSuspension: 'Cambio de puesto' },
];

const vinculos = [
  { usuarioId: 30, nombre: 'María Vega', correo: 'maria@x.cr', personaId: 5, persona: 'María Vega Mora', claveTemporal: false },
  { usuarioId: 31, nombre: 'Pedro Cruz', correo: 'pedro@x.cr', personaId: 6, persona: 'Pedro Cruz Rojas', claveTemporal: true },
  { usuarioId: 7, nombre: 'Yo Mismo', correo: 'yo@x.cr', personaId: 7, persona: 'Yo Mismo', claveTemporal: false },
];

describe('Accesos de planilla (custodia)', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(respuesta: object | null = { pendientes, registrados }, estado = 200) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th' }));
    const f = TestBed.createComponent(AccesosPlanillaComponent);
    await f.whenStable();
    http.expectOne(url).flush(respuesta, estado === 200 ? undefined : { status: estado, statusText: 'Forbidden' });
    await esperar(f);
    if (estado === 200) { http.expectOne(`${url}/vinculos`).flush(vinculos); await esperar(f); }
    return f;
  }

  const etiquetas = (el: HTMLElement) => botones(el).map((b) => b.getAttribute('aria-label') ?? '');

  it('lista_por_confirmar_confirmados_y_suspendidos_con_estado_en_texto', async () => {
    const f = await abrir();
    const t = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(t).toContain('Ana Mora');
    expect(t).toContain('Confirmado');
    expect(t).toContain('Suspendido');
    expect(t).toContain('Cambio de puesto');
  });

  it('nadie_confirma_su_propio_acceso', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(etiquetas(el)).toContain('Confirmar ver de Ana Mora');
    expect(etiquetas(el)).not.toContain('Confirmar ver de Yo Mismo');
    expect(el.textContent).toContain('Acceso propio');
  });

  it('un_acceso_con_clave_temporal_no_se_puede_confirmar', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(etiquetas(el)).not.toContain('Confirmar calcular de Luis Rojas');
    expect(el.textContent).toContain('clave temporal');
  });

  it('confirmar_exige_declarar_la_verificacion_y_pasa_por_step_up', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    botones(el).find((b) => b.getAttribute('aria-label') === 'Confirmar ver de Ana Mora')!.click();
    await esperar(f);
    // Sin declarar que lo verifico con la persona no se envia nada.
    pulsar(el, 'Confirmar acceso');
    await esperar(f);
    http.expectNone(`${url}/confirmar`);
    expect(el.querySelector('#ac-verificado')!.getAttribute('aria-invalid')).toBe('true');

    el.querySelector<HTMLInputElement>('#ac-verificado')!.click();
    await esperar(f);
    pulsar(el, 'Confirmar acceso');
    await esperar(f);
    const r = http.expectOne(`${url}/confirmar`);
    expect(r.request.body).toEqual({ usuarioId: 20, accion: 'ver', verificado: true });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(url).flush({ pendientes: [], registrados });
    await esperar(f);
    http.expectOne(`${url}/vinculos`).flush([]);
    await esperar(f);
  });

  it('suspender_exige_motivo', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    botones(el).find((b) => b.getAttribute('aria-label') === 'Suspender ver de Eva Sol')!.click();
    await esperar(f);
    pulsar(el, 'Confirmar suspensi');
    http.expectNone(`${url}/revocar`);
    await esperar(f);
    const motivo = el.querySelector<HTMLTextAreaElement>('#ac-motivo')!;
    expect(motivo.getAttribute('aria-invalid')).toBe('true');
    llenar(el, 'ac-motivo', 'Ya no labora en planillas');
    pulsar(el, 'Confirmar suspensi');
    const r = http.expectOne(`${url}/revocar`);
    expect(r.request.body).toEqual({ usuarioId: 22, accion: 'ver', motivo: 'Ya no labora en planillas' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(url).flush({ pendientes, registrados });
    await esperar(f);
    http.expectOne(`${url}/vinculos`).flush(vinculos);
    await esperar(f);
  });

  it('sin_custodia_explica_que_la_pantalla_es_de_las_personas_custodias', async () => {
    const f = await abrir(null, 403);
    expect((f.nativeElement as HTMLElement).textContent).toContain('personas custodias');
  });

  it('un_vinculo_con_clave_temporal_no_se_puede_confirmar', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(etiquetas(el)).toContain('Confirmar vínculo de María Vega');
    expect(etiquetas(el)).not.toContain('Confirmar vínculo de Pedro Cruz');
    expect(etiquetas(el)).not.toContain('Confirmar vínculo de Yo Mismo');
    expect(el.textContent).toContain('Vínculos por confirmar');
    expect(el.textContent).toContain('Pedro Cruz Rojas');
  });

  it('confirmar_un_vinculo_exige_declarar_la_verificacion_y_pasa_por_step_up', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    botones(el).find((b) => b.getAttribute('aria-label') === 'Confirmar vínculo de María Vega')!.click();
    await esperar(f);
    pulsar(el, 'Confirmar vínculo');
    await esperar(f);
    http.expectNone(`${url}/vinculos/30/confirmar`);
    expect(el.querySelector('#vi-verificado')!.getAttribute('aria-invalid')).toBe('true');
    el.querySelector<HTMLInputElement>('#vi-verificado')!.click();
    await esperar(f);
    pulsar(el, 'Confirmar vínculo');
    await esperar(f);
    const r = http.expectOne(`${url}/vinculos/30/confirmar`);
    expect(r.request.body).toEqual({ verificado: true });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(url).flush({ pendientes, registrados });
    await esperar(f);
    http.expectOne(`${url}/vinculos`).flush([]);
    await esperar(f);
  });
});
