import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DocumentoCargaComponent } from './documento-carga';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

describe('Carga de documento', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir() {
    const f = TestBed.createComponent(DocumentoCargaComponent);
    f.componentRef.setInput('personaId', 7);
    const subidos: number[] = [];
    f.componentInstance.subido.subscribe(() => subidos.push(1));
    await f.whenStable();
    http.expectOne(`${api}/catalogos/tipos-documentales`).flush([{ id: 4, codigo: 'TIT', nombre: 'T\u00edtulo', activo: true }]);
    await tick(f);
    return { f, el: f.nativeElement as HTMLElement, subidos };
  }
  function archivo(el: HTMLElement, nombre: string, bytes = 10) {
    const i = el.querySelector<HTMLInputElement>('#archivo')!;
    const lista = [new File([new Uint8Array(bytes)], nombre)];
    Object.defineProperty(i, 'files', { configurable: true, value: Object.assign(lista, { item: (n: number) => lista[n] ?? null }) });
    i.dispatchEvent(new Event('change'));
  }
  function tipo(el: HTMLElement) {
    const s = el.querySelector<HTMLSelectElement>('#tipoDocumental')!;
    s.value = '4';
    s.dispatchEvent(new Event('change'));
  }
  const enviar = (el: HTMLElement) => el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

  it('Carga_documento_sobredimensionada_muestra_413', async () => {
    const { f, el } = await abrir();
    archivo(el, 'titulo.pdf');
    tipo(el);
    await f.whenStable();
    enviar(el);
    const r = http.expectOne(`${api}/personas/7/documentos`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body instanceof FormData).toBe(true);
    expect((r.request.body as FormData).get('tipoDocumentalId')).toBe('4');
    expect(((r.request.body as FormData).get('archivo') as File).name).toBe('titulo.pdf');
    r.flush({ title: 'El archivo excede el tama\u00f1o m\u00e1ximo permitido.' }, { status: 413, statusText: 'Payload Too Large' });
    await f.whenStable();
    expect(el.textContent).toContain('supera el tama\u00f1o m\u00e1ximo permitido');
  });

  it('Rechaza_en_la_ui_tipo_no_permitido_y_archivo_grande', async () => {
    const { f, el } = await abrir();
    tipo(el);
    archivo(el, 'virus.exe');
    await f.whenStable();
    enviar(el);
    await f.whenStable();
    http.expectNone(`${api}/personas/7/documentos`);
    expect(el.textContent).toContain('Tipo de archivo no permitido');
    archivo(el, 'grande.pdf', 10 * 1024 * 1024 + 1);
    await f.whenStable();
    enviar(el);
    await f.whenStable();
    http.expectNone(`${api}/personas/7/documentos`);
    expect(el.textContent).toContain('10 MB');
  });

  it('Subida_exitosa_emite_subido', async () => {
    const { f, el, subidos } = await abrir();
    archivo(el, 'ok.pdf');
    tipo(el);
    await f.whenStable();
    enviar(el);
    http.expectOne(`${api}/personas/7/documentos`).flush({ id: 1, nombre: 'ok.pdf' }, { status: 201, statusText: 'Created' });
    await f.whenStable();
    expect(subidos.length).toBe(1);
  });

  it('Muestra_400_del_backend', async () => {
    const { f, el } = await abrir();
    archivo(el, 'ok.pdf');
    tipo(el);
    await f.whenStable();
    enviar(el);
    http.expectOne(`${api}/personas/7/documentos`).flush(
      { errors: { archivo: ['Tipo de archivo no permitido (pdf).'] } }, { status: 400, statusText: 'Bad Request' });
    await f.whenStable();
    expect(el.textContent).toContain('Tipo de archivo no permitido (pdf).');
  });

  it('Con_entidad_amarra_el_documento_a_la_fila', async () => {
    const f = TestBed.createComponent(DocumentoCargaComponent);
    f.componentRef.setInput('personaId', 7);
    f.componentRef.setInput('entidadTipo', 'capacitaciones');
    f.componentRef.setInput('entidadId', 12);
    await f.whenStable();
    http.expectOne(`${api}/catalogos/tipos-documentales`).flush([{ id: 4, codigo: 'TIT', nombre: 'T', activo: true }]);
    await tick(f);
    const el = f.nativeElement as HTMLElement;
    archivo(el, 'diploma.pdf');
    tipo(el);
    await f.whenStable();
    enviar(el);
    const r = http.expectOne(`${api}/personas/7/documentos`);
    const fd = r.request.body as FormData;
    expect(fd.get('entidadTipo')).toBe('capacitaciones');
    expect(fd.get('entidadId')).toBe('12');
    r.flush({ id: 1, nombre: 'diploma.pdf' }, { status: 201, statusText: 'Created' });
    await f.whenStable();
  });

  it('Sin_entidad_no_envia_el_amarre', async () => {
    const { f, el } = await abrir();
    archivo(el, 'ok.pdf');
    tipo(el);
    await f.whenStable();
    enviar(el);
    const r = http.expectOne(`${api}/personas/7/documentos`);
    const fd = r.request.body as FormData;
    expect(fd.has('entidadTipo')).toBe(false);
    expect(fd.has('entidadId')).toBe(false);
    r.flush({ id: 1, nombre: 'ok.pdf' }, { status: 201, statusText: 'Created' });
    await f.whenStable();
  });
});
