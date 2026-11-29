import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { InstitucionesComponent } from './instituciones';
import { environment } from '@env/environment';

const url = `${environment.apiBase}/plataforma/instituciones`;

describe('Instituciones (plataforma)', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function esperar(f: { whenStable(): Promise<unknown> }) {
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
  }

  async function abrir(existentes: unknown[] = []) {
    const f = TestBed.createComponent(InstitucionesComponent);
    await f.whenStable();
    http.expectOne(url).flush(existentes);
    await esperar(f);
    return f;
  }

  function llenar(el: HTMLElement, id: string, v: string) {
    const i = el.querySelector<HTMLInputElement>('#' + id)!;
    i.value = v;
    i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
  }

  const crear = (el: HTMLElement) => [...el.querySelectorAll('button')].find((b) => b.textContent?.includes('Crear'))!.click();

  it('Alta_institucion_muestra_codigo_generado', async () => {
    const f = await abrir([{ id: 1, codigo: 'ifam', nombre: 'IFAM', tipo: 'Publico', paqueteNormativo: 'cr-sector-publico' }]);
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('ifam');
    llenar(el, 'inst-nombre', 'Corporaci\u00f3n XYZ');
    llenar(el, 'inst-tipo', 'Privado');
    llenar(el, 'inst-paquete', 'cr-sector-privado');
    crear(el);
    const r = http.expectOne(url);
    expect(r.request.method).toBe('POST');
    expect(r.request.body.nombre).toBe('Corporaci\u00f3n XYZ');
    expect(r.request.body.tipo).toBe('Privado');
    expect(r.request.body.paqueteNormativo).toBe('cr-sector-privado');
    expect('codigo' in r.request.body).toBe(false);
    r.flush({ id: 2, codigo: 'corporacion-xyz', nombre: 'Corporaci\u00f3n XYZ', tipo: 'Privado', paqueteNormativo: r.request.body.paqueteNormativo });
    await esperar(f);
    expect(el.querySelector('[role="status"]')!.textContent).toContain('corporacion-xyz');
    // se recarga el listado
    http.expectOne(url).flush([{ id: 2, codigo: 'corporacion-xyz', nombre: 'Corporaci\u00f3n XYZ', tipo: 'Privado', paqueteNormativo: 'x' }]);
    await esperar(f);
  });

  it('Codigo_duplicado_409_muestra_el_mensaje', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'inst-nombre', 'IFAM');
    llenar(el, 'inst-codigo', 'ifam');
    llenar(el, 'inst-paquete', 'cr-sector-publico');
    crear(el);
    const r = http.expectOne(url);
    expect(r.request.body.codigo).toBe('ifam');
    r.flush({ error: 'Ya existe una instituci\u00f3n con ese c\u00f3digo.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('Ya existe una instituci\u00f3n con ese c\u00f3digo.');
  });

  it('Formato_de_codigo_400_muestra_el_mensaje', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'inst-nombre', 'XYZ');
    llenar(el, 'inst-codigo', 'Mal Codigo!');
    llenar(el, 'inst-paquete', 'cr-servicio-civil');
    crear(el);
    http.expectOne(url).flush(
      { errors: { codigo: ['El c\u00f3digo debe tener 2 a 40 caracteres: min\u00fasculas, d\u00edgitos y guiones.'] } },
      { status: 400, statusText: 'Bad Request' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('min\u00fasculas');
  });

  it('Sin_paquete_normativo_no_llama_al_api', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'inst-nombre', 'XYZ');
    crear(el);
    http.expectNone(url);
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('paquete');
  });

  it('Nombre_vacio_no_llama_al_api', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    crear(el);
    http.expectNone(url);
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('nombre');
  });
});
