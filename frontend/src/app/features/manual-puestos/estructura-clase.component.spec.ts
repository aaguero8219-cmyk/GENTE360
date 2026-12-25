import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EstructuraClaseComponent } from './estructura-clase.component';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/manual-puestos`;

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const grados = [
  { id: 1, nombre: 'Bachillerato universitario', tipoCategoria: 'Profesional', activo: true },
  { id: 2, nombre: 'Educaci\u00f3n diversificada', tipoCategoria: 'NoProfesional', activo: true },
];

const desc = {
  id: 10, clasePuestoId: 7, version: 2, estado: 'Borrador', codigoClase: 'PROF2',
  proposito: 'Prop', resultadosEsperados: 'Res', impactoGestion: 'Imp', relacionesTrabajo: 'Rel',
  activosEquipoMateriales: 'Act', independenciaFuncional: 'Ind', supervisionEjercida: null, medioAmbiente: 'Amb',
  exigenciasFisicas: null, catalogoGradoAcademicoId: 1, polizaFidelidad: false, personalACargo: 'Ninguno',
  categoria: 'Profesional', observacion: null, fechaCreacion: '2026-12-01T00:00:00Z',
  items: [{ tipo: 'Experiencia', orden: 1, texto: '2 a\u00f1os en gesti\u00f3n' }],
};

const gestor = { sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos: ['manual-puestos.gestionar'] };

describe('EstructuraClase', () => {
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

  async function abrir(respuesta: object | null = desc) {
    TestBed.inject(SesionStore).entrar(jwt(gestor));
    const f = TestBed.createComponent(EstructuraClaseComponent);
    f.componentRef.setInput('claseId', 7);
    await f.whenStable();
    http.expectOne(`${base}/catalogo-grados`).flush(grados);
    const r = http.expectOne(`${base}/clases/7/descripcion`);
    if (respuesta) r.flush(respuesta); else r.flush({}, { status: 404, statusText: 'Not Found' });
    await esperar(f);
    return f;
  }

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const boton = (e: HTMLElement, texto: string) => [...e.querySelectorAll('button')].find((b) => b.textContent?.includes(texto));
  function escribir(e: HTMLElement, id: string, valor: string) {
    const i = e.querySelector<HTMLInputElement | HTMLTextAreaElement>(`#${id}`)!;
    i.value = valor;
    i.dispatchEvent(new Event('input'));
  }

  it('Carga_la_descripcion_por_GET_y_muestra_subtitulos_estado_y_categoria_solo_lectura', async () => {
    const f = await abrir();
    const t = el(f).textContent!;
    for (const s of ['Responsabilidades', 'Contexto funcional', 'Condiciones', 'Competencias', 'Requisitos', 'Informaci\u00f3n adicional']) expect(t).toContain(s);
    expect(t).toContain('Borrador');
    expect(el(f).querySelector<HTMLTextAreaElement>('#md-proposito')!.value).toBe('Prop');
    expect([...el(f).querySelectorAll('input')].some((i) => i.value === '2 a\u00f1os en gesti\u00f3n')).toBe(true);
    const cat = el(f).querySelector<HTMLInputElement>('#md-categoria')!;
    expect(cat.value).toBe('Profesional');
    expect(cat.readOnly).toBe(true);
  });

  it('Guardar_borrador_emite_PUT_con_los_campos_y_sin_categoria', async () => {
    const f = await abrir();
    escribir(el(f), 'md-proposito', 'Nuevo prop\u00f3sito');
    boton(el(f), 'Guardar')!.click();
    const r = http.expectOne(`${base}/clases/7/descripcion`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body.proposito).toBe('Nuevo prop\u00f3sito');
    expect(r.request.body.catalogoGradoAcademicoId).toBe(1);
    expect(r.request.body.items).toEqual([{ tipo: 'Experiencia', texto: '2 a\u00f1os en gesti\u00f3n' }]);
    expect('categoria' in r.request.body).toBe(false);
    r.flush({ ...desc, proposito: 'Nuevo prop\u00f3sito' });
    await esperar(f);
    expect(el(f).textContent).toContain('Borrador guardado');
  });

  it('El_selector_de_grado_actualiza_la_categoria_derivada', async () => {
    const f = await abrir();
    const sel = el(f).querySelector<HTMLSelectElement>('#md-grado')!;
    sel.value = sel.options[[...sel.options].findIndex((o) => o.textContent?.includes('diversificada'))].value;
    sel.dispatchEvent(new Event('change'));
    await esperar(f);
    expect(el(f).querySelector<HTMLInputElement>('#md-categoria')!.value).toBe('No profesional');
  });

  it('No_guarda_sin_obligatorios', async () => {
    const f = await abrir(null);
    boton(el(f), 'Guardar')!.click();
    http.expectNone(`${base}/clases/7/descripcion`);
    await esperar(f);
    expect(el(f).textContent).toContain('obligatorio');
  });

  it('Agregar_item_vacio_bloquea_el_guardado', async () => {
    const f = await abrir();
    boton(el(f), 'Agregar')!.click();
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    http.expectNone(`${base}/clases/7/descripcion`);
    await esperar(f);
    expect(el(f).textContent).toContain('vac\u00edo');
  });

  it('Nueva_version_marcada_con_tooltip_hace_PUT_con_los_edits_y_luego_POST_nueva_version', async () => {
    const f = await abrir({ ...desc, estado: 'Vigente' });
    const chk = el(f).querySelector<HTMLInputElement>('#md-nueva-version')!;
    expect(chk.closest('label')!.getAttribute('title')).toBe('Se marca si genera una nueva versi\u00f3n.');
    chk.click();
    await esperar(f);
    escribir(el(f), 'md-proposito', 'Editado');
    boton(el(f), 'Enviar nueva versi\u00f3n')!.click();
    const put = http.expectOne(`${base}/clases/7/descripcion`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body.proposito).toBe('Editado');
    http.expectNone(`${base}/clases/7/descripcion/nueva-version`);
    put.flush({ ...desc, version: 3, estado: 'Borrador', proposito: 'Editado' });
    await esperar(f);
    const r = http.expectOne(`${base}/clases/7/descripcion/nueva-version`);
    expect(r.request.method).toBe('POST');
    r.flush({ ...desc, version: 3, estado: 'Pendiente', proposito: 'Editado' });
    await esperar(f);
    expect(el(f).textContent).toContain('Pendiente');
  });

  it('Nueva_version_no_envia_si_el_PUT_falla', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLInputElement>('#md-nueva-version')!.click();
    await esperar(f);
    boton(el(f), 'Enviar nueva versi\u00f3n')!.click();
    http.expectOne(`${base}/clases/7/descripcion`).flush({ error: 'x' }, { status: 500, statusText: 'Err' });
    await esperar(f);
    http.expectNone(`${base}/clases/7/descripcion/nueva-version`);
  });
});
