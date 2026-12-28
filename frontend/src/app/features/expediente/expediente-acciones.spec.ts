import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { ExpedienteComponent } from './expediente';
import { environment } from '@env/environment';
import { atenderDatosFamiliares } from './expediente.testing';

const api = environment.apiBase;
const base = `${api}/personas/7`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

const resumen = (estado: string, total = 0) => ({
  persona: { id: 7, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-1234-5678', nombre: 'Luis', primerApellido: 'Rodriguez',
    estado, fechaIngreso: '2017-02-12', fechaBaseAntiguedad: '2017-02-12' },
  fecha: '2026-11-28',
  nombramientoVigente: null,
  antiguedad: { anios: 9, meses: 9, semanas: 2, dias: 1, diasTotales: 3600, diasNoComputables: 0 },
  atestados: { grados: total, certificaciones: 0, capacitaciones: 0, experiencias: 0, idiomas: 0, total, porEstado: {} },
  documentos: 0,
});
const sinAtestados = { grados: [], certificaciones: [], capacitaciones: [], experiencias: [], idiomas: [] };

describe('Expediente: acciones y refresco', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [proveerStepUpDirecto(), provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: '7' })).asObservable() } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { atenderDatosFamiliares(http); http.verify(); });

  async function abrir(estado = 'Activo') {
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${base}/expediente`).flush(resumen(estado));
    await tick(f);
    return { f, el: f.nativeElement as HTMLElement };
  }
  const click = (el: HTMLElement, texto: string) =>
    [...el.querySelectorAll<HTMLElement>('button')].find(b => b.textContent?.includes(texto))!.click();
  const hay = (el: HTMLElement, texto: string) => [...el.querySelectorAll('button')].some(b => b.textContent?.includes(texto));
  function poner(el: HTMLElement, id: string, v: string) {
    const i = el.querySelector<HTMLInputElement | HTMLSelectElement>('#' + id)!;
    i.value = v;
    i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input'));
  }
  const enviar = (el: HTMLElement) => el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

  it('Cese_vuelve_a_pedir_el_resumen_y_la_persona_queda_pasiva', async () => {
    const { f, el } = await abrir('Activo');
    click(el, 'Nombramientos');
    http.expectOne(`${base}/nombramientos`).flush([]);
    await tick(f);
    expect(hay(el, 'Registrar cese')).toBe(true);
    click(el, 'Registrar cese');
    await tick(f);
    poner(el, 'motivo', 'Renuncia');
    await tick(f);
    enviar(el);
    http.expectOne(`${base}/cese`).flush({ id: 1 }, { status: 201, statusText: 'Created' });
    await tick(f);
    // El estado Pasivo viene del servidor, no del texto del formulario.
    http.expectOne(`${base}/expediente`).flush(resumen('Pasivo'));
    http.expectOne(`${base}/nombramientos`).flush([]);
    await tick(f);
    expect(el.textContent).toContain('Pasivo');
    expect(hay(el, 'Registrar cese')).toBe(false);
    expect(el.querySelector('[role="status"]')?.textContent).toContain('Cese registrado');
  });

  it('Registrar_atestado_refresca_atestados_y_resumen', async () => {
    const { f, el } = await abrir();
    click(el, 'Atestados');
    http.expectOne(`${base}/atestados`).flush(sinAtestados);
    await tick(f);
    click(el, 'Registrar atestado');
    await tick(f);
    http.expectOne(`${api}/catalogos/niveles-academicos`).flush([{ id: 3, nombre: 'Maestria' }]);
    http.expectOne(`${api}/catalogos/instituciones-educativas`).flush([{ id: 9, nombre: 'UCR' }]);
    http.expectOne(`${api}/catalogos/paises`).flush([]);
    await tick(f);
    const tipo = el.querySelector<HTMLSelectElement>('#tipo')!;
    tipo.value = 'idiomas';
    tipo.dispatchEvent(new Event('change'));
    await tick(f);
    poner(el, 'f-nombre', 'Ingles');
    poner(el, 'f-nivel', 'B2');
    await tick(f);
    enviar(el);
    http.expectOne(`${base}/atestados/idiomas`).flush({ id: 5, estadoVerificacion: 'Pendiente' }, { status: 201, statusText: 'Created' });
    await tick(f);
    http.expectOne(`${base}/expediente`).flush(resumen('Activo', 1));
    http.expectOne(`${base}/atestados`).flush({ ...sinAtestados, idiomas: [{ tipo: 'idioma', id: 5, personaId: 7, nombre: 'Ingles', nivel: 'B2', estadoVerificacion: 'Pendiente' }] });
    await tick(f);
    expect(el.textContent).toContain('Ingles (B2)');
    expect(el.querySelector('[role="status"]')?.textContent).toContain('Estado de verificaci\u00f3n: Pendiente');
  });

  it('Subir_documento_refresca_documentos_y_resumen', async () => {
    const { f, el } = await abrir();
    click(el, 'Documentos');
    http.expectOne(`${base}/documentos`).flush([]);
    await tick(f);
    click(el, 'Subir documento');
    await tick(f);
    http.expectOne(`${api}/catalogos/tipos-documentales`).flush([{ id: 4, codigo: 'T', nombre: 'Titulo', activo: true }]);
    await tick(f);
    const lista = [new File([new Uint8Array(5)], 'a.pdf')];
    Object.defineProperty(el.querySelector('#archivo')!, 'files', { value: Object.assign(lista, { item: (n: number) => lista[n] ?? null }) });
    el.querySelector('#archivo')!.dispatchEvent(new Event('change'));
    poner(el, 'tipoDocumental', '4');
    await tick(f);
    enviar(el);
    http.expectOne(`${base}/documentos`).flush({ id: 1, nombre: 'a.pdf' }, { status: 201, statusText: 'Created' });
    await tick(f);
    http.expectOne(`${base}/expediente`).flush(resumen('Activo'));
    http.expectOne(`${base}/documentos`).flush([{ id: 1, personaId: 7, nombre: 'a.pdf', tamanoBytes: 5 }]);
    await tick(f);
    expect(el.textContent).toContain('a.pdf');
  });
});
