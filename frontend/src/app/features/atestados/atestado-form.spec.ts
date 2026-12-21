import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AtestadoFormComponent } from './atestado-form';
import { environment } from '@env/environment';

const api = environment.apiBase;

describe('Registrar atestado', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir() {
    const f = TestBed.createComponent(AtestadoFormComponent);
    f.componentRef.setInput('personaId', 7);
    const registrados: string[] = [];
    f.componentInstance.registrado.subscribe(e => registrados.push(e));
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    return { f, el, registrados };
  }
  async function cargarCatalogos(f: { whenStable(): Promise<unknown> }) {
    http.expectOne(`${api}/catalogos/niveles-academicos`).flush([{ id: 3, nombre: 'Maestr\u00eda' }]);
    http.expectOne(`${api}/catalogos/instituciones-educativas`).flush([{ id: 9, nombre: 'UCR' }]);
    http.expectOne(`${api}/catalogos/paises`).flush([{ id: 1, nombre: 'Costa Rica' }]);
    await new Promise(r => setTimeout(r));
    await f.whenStable();
  }
  function poner(el: HTMLElement, id: string, v: string) {
    const i = el.querySelector<HTMLInputElement | HTMLSelectElement>('#' + id)!;
    i.value = v;
    i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input'));
  }
  const enviar = (el: HTMLElement) => el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
  const elegirTipo = async (f: { whenStable(): Promise<unknown> }, el: HTMLElement, t: string) => { poner(el, 'tipo', t); await f.whenStable(); };

  it('Registrar_grado_exige_obligatorios_y_queda_pendiente', async () => {
    const { f, el, registrados } = await abrir();
    await cargarCatalogos(f);
    enviar(el);
    await f.whenStable();
    http.expectNone(`${api}/personas/7/atestados/grados`);
    expect(el.textContent).toContain('La carrera es obligatoria');
    expect(el.textContent).toContain('El nivel acad\u00e9mico es obligatorio');

    poner(el, 'f-nivelAcademicoId', '3');
    poner(el, 'f-institucionEducativaId', '9');
    poner(el, 'f-carrera', 'Ingenier\u00eda en Sistemas');
    poner(el, 'f-titulo', 'Maestr\u00eda en TI');
    poner(el, 'f-fechaObtencion', '2020-05-01');
    poner(el, 'f-numeroTituloRegistro', 'REG-1');
    await f.whenStable();
    enviar(el);
    const r = http.expectOne(`${api}/personas/7/atestados/grados`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({
      nivelAcademicoId: 3, institucionEducativaId: 9, carrera: 'Ingenier\u00eda en Sistemas', titulo: 'Maestr\u00eda en TI',
      fechaObtencion: '2020-05-01', numeroTituloRegistro: 'REG-1',
    });
    r.flush({ id: 1, estadoVerificacion: 'Pendiente' }, { status: 201, statusText: 'Created' });
    await f.whenStable();
    expect(el.textContent).toContain('Estado de verificaci\u00f3n: Pendiente');
    expect(registrados).toEqual(['Pendiente']);
  });

  it('Capacitacion_rechaza_fecha_invalida_en_la_ui', async () => {
    const { f, el } = await abrir();
    await cargarCatalogos(f);
    await elegirTipo(f, el, 'capacitaciones');
    poner(el, 'f-nombre', 'Curso Angular');
    poner(el, 'f-modalidad', 'Aprovechamiento');
    poner(el, 'f-horas', '0');
    poner(el, 'f-fechaInicio', '2026-03-10');
    poner(el, 'f-fechaFin', '2026-03-01');
    await f.whenStable();
    enviar(el);
    await f.whenStable();
    http.expectNone(`${api}/personas/7/atestados/capacitaciones`);
    expect(el.textContent).toContain('Las horas deben ser mayores que cero');
    expect(el.textContent).toContain('La fecha de finalizaci\u00f3n no puede ser anterior a la fecha de inicio');
  });

  it('Capacitacion_envia_fecha_de_reconocimiento_y_vencimiento', async () => {
    const { f, el } = await abrir();
    await cargarCatalogos(f);
    await elegirTipo(f, el, 'capacitaciones');
    expect(el.querySelector('#f-fechaReconocimiento')).not.toBeNull();
    expect(el.querySelector('#f-fechaVencimiento')).not.toBeNull();
    poner(el, 'f-nombre', 'Curso Angular');
    poner(el, 'f-modalidad', 'Aprovechamiento');
    poner(el, 'f-horas', '40');
    poner(el, 'f-fechaInicio', '2026-03-01');
    poner(el, 'f-fechaReconocimiento', '2026-04-01');
    poner(el, 'f-fechaVencimiento', '2028-04-01');
    await f.whenStable();
    enviar(el);
    const r = http.expectOne(`${api}/personas/7/atestados/capacitaciones`);
    expect(r.request.body).toMatchObject({ fechaReconocimiento: '2026-04-01', fechaVencimiento: '2028-04-01' });
    r.flush({ id: 1, estadoVerificacion: 'Pendiente' }, { status: 201, statusText: 'Created' });
    await f.whenStable();
  });

  it('Capacitacion_rechaza_vencimiento_anterior_al_inicio', async () => {
    const { f, el } = await abrir();
    await cargarCatalogos(f);
    await elegirTipo(f, el, 'capacitaciones');
    poner(el, 'f-nombre', 'Curso');
    poner(el, 'f-modalidad', 'Aprovechamiento');
    poner(el, 'f-horas', '8');
    poner(el, 'f-fechaInicio', '2026-03-10');
    poner(el, 'f-fechaVencimiento', '2026-03-01');
    await f.whenStable();
    enviar(el);
    await f.whenStable();
    http.expectNone(`${api}/personas/7/atestados/capacitaciones`);
    expect(el.textContent).toContain('vencimiento no puede ser anterior');
  });

  it('Grado_incluye_fecha_de_reconocimiento', async () => {
    const { f, el } = await abrir();
    await cargarCatalogos(f);
    expect(el.querySelector('#f-fechaReconocimiento')).not.toBeNull();
  });

  it('Muestra_el_mensaje_400_del_backend', async () => {
    const { f, el } = await abrir();
    await cargarCatalogos(f);
    await elegirTipo(f, el, 'idiomas');
    poner(el, 'f-nombre', 'Ingl\u00e9s');
    poner(el, 'f-nivel', 'B2');
    await f.whenStable();
    enviar(el);
    http.expectOne(`${api}/personas/7/atestados/idiomas`).flush(
      { errors: { nivel: ['El nivel no es v\u00e1lido.'] } }, { status: 400, statusText: 'Bad Request' });
    await f.whenStable();
    expect(el.textContent).toContain('El nivel no es v\u00e1lido.');
  });
});

describe('Editar atestado', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('Modo_edicion_prellena_bloquea_el_tipo_y_guarda_con_PUT', async () => {
    const f = TestBed.createComponent(AtestadoFormComponent);
    f.componentRef.setInput('personaId', 7);
    f.componentRef.setInput('edicion', { tipo: 'idiomas', id: 5, valores: { nombre: 'Ingl\u00e9s', nivel: 'B2' } });
    const editados: number[] = [];
    f.componentInstance.editado.subscribe(() => editados.push(1));
    await f.whenStable();
    for (const c of ['niveles-academicos', 'instituciones-educativas', 'paises']) http.expectOne(`${api}/catalogos/${c}`).flush([]);
    await new Promise(r => setTimeout(r));
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Editar atestado');
    expect(el.querySelector<HTMLSelectElement>('#tipo')!.disabled).toBe(true);
    expect(el.querySelector<HTMLInputElement>('#f-nombre')!.value).toBe('Ingl\u00e9s');
    const i = el.querySelector<HTMLInputElement>('#f-nombre')!;
    i.value = 'Franc\u00e9s';
    i.dispatchEvent(new Event('input'));
    await f.whenStable();
    el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const req = http.expectOne(`${api}/personas/7/atestados/idiomas/5`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ nombre: 'Franc\u00e9s', nivel: 'B2' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await new Promise(r => setTimeout(r));
    await f.whenStable();
    expect(editados.length).toBe(1);
  });
});
