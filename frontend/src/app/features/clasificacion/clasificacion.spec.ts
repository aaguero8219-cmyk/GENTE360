import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ClasificacionComponent } from './clasificacion';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/catalogos`;

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const clase = {
  id: 1, codigo: 'PROF2', nombre: 'Profesional de Servicio Civil 2', estrato: 'Profesional', nivelNumerico: 2, subnivel: null,
  esClaseAncha: false, claseAnchaPadreId: null, regimen: 'ServicioCivil', categoriaSalarialId: null, fuenteNormativa: null,
  vigenteDesde: '2026-01-01', vigenteHasta: null, activo: true,
};

describe('Clasificacion', () => {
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

  function recargar() {
    http.expectOne(`${base}/clases-puesto`).flush([clase]);
    http.expectOne(`${base}/especialidades`).flush([]);
    http.expectOne(`${base}/categorias-salariales`).flush([]);
  }

  async function abrir(token: object) {
    TestBed.inject(SesionStore).entrar(jwt(token));
    const f = TestBed.createComponent(ClasificacionComponent);
    await f.whenStable();
    recargar();
    await esperar(f);
    return f;
  }

  const boton = (el: HTMLElement, texto: string) => [...el.querySelectorAll('button')].find((b) => b.textContent?.includes(texto));
  const admin = { sub: 'u1', institucion_id: 'i1', role: ['admin'], permisos: ['catalogos.editar'] };

  it('Lista_las_clases_por_GET', async () => {
    const f = await abrir(admin);
    expect((f.nativeElement as HTMLElement).textContent).toContain('Profesional de Servicio Civil 2');
  });

  it('Crear_clase_emite_POST_con_el_cuerpo', async () => {
    const f = await abrir(admin);
    const el = f.nativeElement as HTMLElement;
    boton(el, 'Nueva')!.click();
    await f.whenStable();
    const set = (id: string, v: string) => {
      const i = el.querySelector<HTMLInputElement>('#cl-' + id)!;
      i.value = v;
      i.dispatchEvent(new Event('input'));
    };
    set('codigo', 'TEC1');
    set('nombre', 'T\u00e9cnico 1');
    set('estrato', 'T\u00e9cnico');
    set('vigenteDesde', '2026-01-01');
    boton(el, 'Guardar')!.click();
    const r = http.expectOne(`${base}/clases-puesto`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toMatchObject({ codigo: 'TEC1', nombre: 'T\u00e9cnico 1', estrato: 'T\u00e9cnico', regimen: 'ServicioCivil', vigenteDesde: '2026-01-01', activo: true });
    r.flush({ ...clase, id: 2 });
    await esperar(f);
    recargar();
    await esperar(f);
  });

  it('Importar_sube_FormData_multipart_y_muestra_el_resultado', async () => {
    const f = await abrir(admin);
    const el = f.nativeElement as HTMLElement;
    const input = el.querySelector<HTMLInputElement>('input[type="file"]')!;
    const archivo = new File(['a;b'], 'relacion.csv', { type: 'text/csv' });
    Object.defineProperty(input, 'files', { value: [archivo], configurable: true });
    input.dispatchEvent(new Event('change'));
    await f.whenStable();
    boton(el, 'Importar')!.click();
    const r = http.expectOne(`${base}/importar`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body instanceof FormData).toBe(true);
    expect((r.request.body as FormData).get('archivo')).toBeInstanceOf(File);
    r.flush({ creados: 3, actualizados: 1, omitidos: 0, errores: [{ fila: 7, mensaje: 'Clase inexistente' }] });
    await esperar(f);
    expect(el.textContent).toContain('Clase inexistente');
    expect(el.textContent).toContain('Fila 7');
    recargar();
    await esperar(f);
    expect((boton(el, 'Importar') as HTMLButtonElement).disabled).toBe(true);
  });

  it('Sin_catalogos_editar_no_hay_botones_de_escritura', async () => {
    const f = await abrir({ sub: 'u1', institucion_id: 'i1', role: ['admin'], permisos: ['personas.ver'] });
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Profesional de Servicio Civil 2');
    const txt = [...el.querySelectorAll('button')].map((b) => b.textContent?.trim()).join('|');
    for (const t of ['Nueva', 'Editar', 'Desactivar', 'Importar']) expect(txt).not.toContain(t);
    expect(el.querySelector('input[type="file"]')).toBeNull();
  });
});
