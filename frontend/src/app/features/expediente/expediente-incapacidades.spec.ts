import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { ExpedienteComponent } from './expediente';
import { environment } from '@env/environment';
import { Autorizacion } from '@core/auth/autorizacion';
import { atenderDatosFamiliares } from './expediente.testing';

const api = environment.apiBase;
const base = `${api}/personas/7`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

const resumen = {
  persona: { id: 7, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-1234-5678', nombre: 'Luis', primerApellido: 'Rodriguez',
    estado: 'Activo', fechaIngreso: '2017-02-12', fechaBaseAntiguedad: '2017-02-12' },
  fecha: '2026-11-28', nombramientoVigente: null,
  antiguedad: { anios: 9, meses: 9, semanas: 2, dias: 1, diasTotales: 3600, diasNoComputables: 0 },
  atestados: { grados: 0, certificaciones: 0, capacitaciones: 0, experiencias: 0, idiomas: 0, total: 0, porEstado: {} },
  documentos: 0,
};
const tipos = [
  { id: 1, nombre: 'Enfermedad', codigo: 'ENF', emisora: 'CCSS', porcentajeSubsidio: 60, diasComplemento: null, cuentaAntiguedad: true, activo: true },
  { id: 2, nombre: 'Riesgo de trabajo', codigo: 'RT', emisora: 'INS', porcentajeSubsidio: 100, diasComplemento: null, cuentaAntiguedad: false, activo: true },
];
const inc = (id: number, estado: string) => ({
  id, personaId: 7, tipoIncapacidadId: 1, boleta: 'B-' + id, fechaInicio: '2026-12-01', fechaFin: '2026-12-10', dias: 10,
  diagnostico: null, incapacidadOrigenId: null, observacion: null, estado, fechaCreacion: '2026-11-30T10:00:00Z',
  fechaAnulacion: null, motivoAnulacion: null, periodoNoComputableId: null, tipoNombre: "Enfermedad desact", emisora: "CCSS",
});

describe('Expediente: pestana Incapacidades', () => {
  let http: HttpTestingController;
  function config(permisos: string[]) {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } },
        { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: '7' })).asObservable() } }],
    });
    http = TestBed.inject(HttpTestingController);
  }
  afterEach(() => { atenderDatosFamiliares(http); http.verify(); });

  const click = (el: HTMLElement, texto: string) =>
    [...el.querySelectorAll<HTMLElement>('button')].find(b => b.textContent?.trim() === texto)!.click();
  const q = (el: HTMLElement, s: string) => el.querySelector<HTMLInputElement>(s)!;
  function poner(el: HTMLElement, sel: string, v: string) {
    const i = q(el, sel);
    i.value = v;
    i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
  }

  async function abrir(lista: object[] = [inc(5, 'Registrada')]) {
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${base}/expediente`).flush(resumen);
    await tick(f);
    const el = f.nativeElement as HTMLElement;
    click(el, 'Incapacidades');
    http.expectOne(r => r.url === `${api}/incapacidades/tipos?soloActivos=true`).flush(tipos);
    http.expectOne(`${base}/incapacidades`).flush(lista);
    await tick(f);
    f.detectChanges();
    return { f, el };
  }
  async function recargar(f: { whenStable(): Promise<unknown> }, lista: object[] = []) {
    await tick(f);
    http.expectOne(r => r.url === `${api}/incapacidades/tipos?soloActivos=true`).flush(tipos);
    http.expectOne(`${base}/incapacidades`).flush(lista);
    await tick(f);
  }

  it('Lista_las_incapacidades_con_tipo_y_emisora', async () => {
    config(['incapacidades.registrar']);
    const { el } = await abrir();
    expect(el.textContent).toContain('Enfermedad desact');
    expect(el.textContent).toContain('CCSS');
    expect(el.textContent).toContain('B-5');
  });

  it('Registra_una_incapacidad_con_los_campos_del_formulario', async () => {
    config(['incapacidades.registrar']);
    const { f, el } = await abrir();
    poner(el, '#inc-tipo', '2');
    poner(el, '#inc-desde', '2026-12-14');
    poner(el, '#inc-hasta', '2026-12-18');
    poner(el, '#inc-boleta', ' B-77 ');
    el.querySelector<HTMLFormElement>('#form-incapacidades')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${base}/incapacidades`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ tipoIncapacidadId: 2, fechaInicio: '2026-12-14', fechaFin: '2026-12-18', boleta: 'B-77' });
    r.flush(inc(6, 'Registrada'));
    await recargar(f);
  });

  it('Prorroga_revela_el_origen_y_lo_envia', async () => {
    config(['incapacidades.registrar']);
    const { f, el } = await abrir();
    expect(el.querySelector('#inc-origen')).toBeNull();
    const chk = q(el, '#inc-prorroga');
    chk.checked = true;
    chk.dispatchEvent(new Event('change'));
    f.detectChanges();
    await f.whenStable();
    expect(el.querySelector('#inc-origen')).not.toBeNull();
    poner(el, '#inc-tipo', '1');
    poner(el, '#inc-desde', '2026-12-11');
    poner(el, '#inc-hasta', '2026-12-20');
    poner(el, '#inc-boleta', 'B-8');
    poner(el, '#inc-origen', '5');
    el.querySelector<HTMLFormElement>('#form-incapacidades')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${base}/incapacidades`);
    expect(r.request.body.incapacidadOrigenId).toBe(5);
    r.flush(inc(6, 'Registrada'));
    await recargar(f);
  });

  it('Anular_pide_el_motivo_y_llama_al_API', async () => {
    config(['incapacidades.registrar']);
    const { f, el } = await abrir();
    click(el, 'Anular');
    f.detectChanges();
    await f.whenStable();
    const area = el.querySelector<HTMLTextAreaElement>('g360-motivo-form textarea')!;
    area.value = 'Boleta duplicada';
    area.dispatchEvent(new Event('input'));
    click(el, 'Anular incapacidad');
    const r = http.expectOne(`${base}/incapacidades/5/anular`);
    expect(r.request.body).toEqual({ motivo: 'Boleta duplicada' });
    r.flush(inc(5, 'Anulada'));
    await recargar(f, [inc(5, 'Anulada')]);
  });

  it('Sin_el_permiso_registrar_la_pestana_no_se_ofrece', async () => {
    config([]);
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${base}/expediente`).flush(resumen);
    await tick(f);
    const el = f.nativeElement as HTMLElement;
    const botones = [...el.querySelectorAll<HTMLElement>('button')].map(b => b.textContent ?? '');
    expect(botones.some(t => t.includes('Incapacidades'))).toBe(false);
    expect(botones.some(t => t.includes('Permisos'))).toBe(true);
  });

  it('Anulada_no_ofrece_anular', async () => {
    config(['incapacidades.registrar']);
    const { el } = await abrir([inc(5, 'Anulada')]);
    expect(el.querySelector('button[name="anular-incapacidad"]')).toBeNull();
  });
});
