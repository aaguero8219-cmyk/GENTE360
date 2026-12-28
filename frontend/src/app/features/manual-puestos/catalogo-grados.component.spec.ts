import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CatalogoGradosComponent } from './catalogo-grados.component';
import { Autorizacion } from '@core/auth/autorizacion';
import { environment } from '@env/environment';

const api = environment.apiBase;
const url = `${api}/manual-puestos/catalogo-grados`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };
const grados = [
  { id: 1, nombre: 'Licenciatura', tipoCategoria: 'Profesional', activo: true },
  { id: 2, nombre: 'Bachillerato de colegio', tipoCategoria: 'NoProfesional', activo: true },
];

describe('CatalogoGrados', () => {
  let http: HttpTestingController;
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

  async function abrir(puede: boolean) {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Autorizacion, useValue: { tienePermiso: (p: string) => puede && p === 'catalogos.editar' } }],
    });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(CatalogoGradosComponent);
    await f.whenStable();
    http.expectOne(url).flush(grados);
    await tick(f);
    return f;
  }
  afterEach(() => http.verify());

  it('lista_los_grados_con_nombre_tipo_y_estado', async () => {
    const f = await abrir(true);
    const t = el(f).textContent!;
    expect(t).toContain('Licenciatura');
    expect(t).toContain('Profesional');
    expect(t).toContain('No profesional');
  });

  it('crear_envia_POST_con_nombre_y_tipo_categoria', async () => {
    const f = await abrir(true);
    el(f).querySelector<HTMLButtonElement>('button[name="nuevo"]')!.click();
    await tick(f);
    const nombre = el(f).querySelector<HTMLInputElement>('input[name="nombre"]')!;
    nombre.value = 'Maestr\u00eda'; nombre.dispatchEvent(new Event('input'));
    const tipo = el(f).querySelector<HTMLSelectElement>('select[name="tipo"]')!;
    tipo.value = 'Profesional'; tipo.dispatchEvent(new Event('change'));
    await tick(f);
    el(f).querySelector<HTMLButtonElement>('button[name="guardar"]')!.click();
    const r = http.expectOne(url);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ nombre: 'Maestr\u00eda', tipoCategoria: 'Profesional', activo: true });
    r.flush({ id: 3, nombre: 'Maestr\u00eda', tipoCategoria: 'Profesional', activo: true });
    await tick(f);
    http.expectOne(url).flush([...grados, { id: 3, nombre: 'Maestr\u00eda', tipoCategoria: 'Profesional', activo: true }]);
    await tick(f);
    expect(el(f).textContent).toContain('Maestr\u00eda');
  });

  it('crear_sin_nombre_o_sin_tipo_no_envia', async () => {
    const f = await abrir(true);
    el(f).querySelector<HTMLButtonElement>('button[name="nuevo"]')!.click();
    await tick(f);
    expect(el(f).querySelector<HTMLButtonElement>('button[name="guardar"]')!.disabled).toBe(true);
  });

  it('editar_envia_PUT_con_los_cambios', async () => {
    const f = await abrir(true);
    el(f).querySelector<HTMLButtonElement>('button[name="editar-2"]')!.click();
    await tick(f);
    const tipo = el(f).querySelector<HTMLSelectElement>('select[name="tipo"]')!;
    tipo.value = 'Profesional'; tipo.dispatchEvent(new Event('change'));
    await tick(f);
    el(f).querySelector<HTMLButtonElement>('button[name="guardar"]')!.click();
    const r = http.expectOne(`${url}/2`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ nombre: 'Bachillerato de colegio', tipoCategoria: 'Profesional', activo: true });
    r.flush({});
    await tick(f);
    http.expectOne(url).flush(grados);
  });

  it('inactivar_hace_PUT_con_activo_false_y_activar_lo_revierte', async () => {
    const f = await abrir(true);
    el(f).querySelector<HTMLButtonElement>('button[name="inactivar-1"]')!.click();
    const r = http.expectOne(`${url}/1`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ nombre: 'Licenciatura', tipoCategoria: 'Profesional', activo: false });
    r.flush({});
    await tick(f);
    http.expectOne(url).flush([{ ...grados[0], activo: false }, grados[1]]);
    await tick(f);
    expect(el(f).querySelector('button[name="activar-1"]')).not.toBeNull();
    expect(el(f).textContent).toContain('Inactivo');
  });

  it('sin_permiso_no_hay_botones_de_escritura', async () => {
    const f = await abrir(false);
    expect(el(f).textContent).toContain('Licenciatura');
    expect(el(f).querySelector('button[name="nuevo"]')).toBeNull();
    expect(el(f).querySelector('button[name="editar-1"]')).toBeNull();
    expect(el(f).querySelector('button[name="inactivar-1"]')).toBeNull();
  });
});
