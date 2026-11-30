import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { RolesComponent } from './roles';
import { Autorizacion } from '@core/auth/autorizacion';
import { environment } from '@env/environment';

const base = environment.apiBase;

const roles = [
  { id: 1, nombre: 'Administrador', esAdmin: true, activo: true, permisos: ['roles.ver', 'roles.editar'] },
  { id: 2, nombre: 'Consulta', esAdmin: false, activo: true, permisos: ['personas.ver'] },
];
const catalogo = [
  { recurso: 'personas', accion: 'ver', clave: 'personas.ver' },
  { recurso: 'personas', accion: 'editar', clave: 'personas.editar' },
  { recurso: 'roles', accion: 'ver', clave: 'roles.ver' },
  { recurso: 'roles', accion: 'editar', clave: 'roles.editar' },
];

describe('Roles', () => {
  let http: HttpTestingController;

  function config(puedeEditar: boolean) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: Autorizacion, useValue: { tienePermiso: () => puedeEditar } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  }
  afterEach(() => http.verify());

  async function esperar(f: { whenStable(): Promise<unknown> }) {
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
  }

  async function abrir(puedeEditar: boolean) {
    config(puedeEditar);
    const f = TestBed.createComponent(RolesComponent);
    await f.whenStable();
    http.expectOne(`${base}/roles`).flush(roles);
    http.expectOne(`${base}/permisos`).flush(catalogo);
    await esperar(f);
    return f;
  }

  const boton = (el: HTMLElement, texto: string) => [...el.querySelectorAll('button')].find((b) => b.textContent?.includes(texto))!;
  const check = (el: HTMLElement, clave: string) => el.querySelector<HTMLInputElement>(`input[data-clave="${clave}"]`)!;

  async function llenarNombre(f: { whenStable(): Promise<unknown> }, el: HTMLElement, v: string) {
    const i = el.querySelector<HTMLInputElement>('#rol-nombre')!;
    i.value = v;
    i.dispatchEvent(new Event('input'));
    await f.whenStable();
  }

  it('Lista_roles_con_su_estado_y_permisos', async () => {
    const f = await abrir(true);
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Administrador');
    expect(el.textContent).toContain('Consulta');
    expect(el.textContent).toContain('2 permisos');
    expect(el.textContent).toContain('1 permisos');
  });

  it('Editor_agrupa_permisos_por_recurso', async () => {
    const f = await abrir(true);
    const el = f.nativeElement as HTMLElement;
    boton(el, 'Nuevo rol').click();
    await f.whenStable();
    expect(el.querySelectorAll('input[data-clave]').length).toBe(4);
    const titulos = [...el.querySelectorAll('strong')].map((s) => s.textContent?.trim());
    expect(titulos).toEqual(['personas', 'roles']);
  });

  it('Crear_rol_postea_nombre_esAdmin_y_permisos_marcados', async () => {
    const f = await abrir(true);
    const el = f.nativeElement as HTMLElement;
    boton(el, 'Nuevo rol').click();
    await f.whenStable();
    await llenarNombre(f, el, 'Auditor');
    const a = check(el, 'personas.ver'); a.checked = true; a.dispatchEvent(new Event('change'));
    const b = check(el, 'roles.ver'); b.checked = true; b.dispatchEvent(new Event('change'));
    await f.whenStable();
    boton(el, 'Guardar').click();
    const r = http.expectOne(`${base}/roles`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body.nombre).toBe('Auditor');
    expect(r.request.body.esAdmin).toBe(false);
    expect([...r.request.body.permisos].sort()).toEqual(['personas.ver', 'roles.ver']);
    r.flush({ id: 9 });
    await esperar(f);
    http.expectOne(`${base}/roles`).flush(roles);
    http.expectOne(`${base}/permisos`).flush(catalogo);
    await esperar(f);
  });

  it('Editar_rol_precarga_permisos_y_hace_PUT', async () => {
    const f = await abrir(true);
    const el = f.nativeElement as HTMLElement;
    [...el.querySelectorAll('button')].filter((b) => b.textContent?.includes('Editar'))[1].click();
    await f.whenStable();
    expect(check(el, 'personas.ver').checked).toBe(true);
    expect(check(el, 'roles.ver').checked).toBe(false);
    boton(el, 'Guardar').click();
    const r = http.expectOne(`${base}/roles/2`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ nombre: 'Consulta', esAdmin: false, activo: true, permisos: ['personas.ver'] });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/roles`).flush(roles);
    http.expectOne(`${base}/permisos`).flush(catalogo);
    await esperar(f);
  });

  it('Conflicto_409_muestra_mensaje_de_invariante', async () => {
    const f = await abrir(true);
    const el = f.nativeElement as HTMLElement;
    [...el.querySelectorAll('button')].filter((b) => b.textContent?.includes('Editar'))[0].click();
    await f.whenStable();
    boton(el, 'Guardar').click();
    http.expectOne(`${base}/roles/1`).flush({}, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('sin un rol administrador');
  });

  it('Desactivar_llama_DELETE_tras_confirmar', async () => {
    const f = await abrir(true);
    const el = f.nativeElement as HTMLElement;
    const conf = vi.spyOn(window, 'confirm').mockReturnValue(true);
    boton(el, 'Desactivar').click();
    const r = http.expectOne(`${base}/roles/1`);
    expect(r.request.method).toBe('DELETE');
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/roles`).flush(roles);
    http.expectOne(`${base}/permisos`).flush(catalogo);
    await esperar(f);
    conf.mockRestore();
  });

  it('Sin_roles_editar_oculta_controles_de_escritura', async () => {
    const f = await abrir(false);
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Consulta');
    const txt = [...el.querySelectorAll('button')].map((b) => b.textContent?.trim()).join('|');
    expect(txt).not.toContain('Nuevo');
    expect(txt).not.toContain('Editar');
    expect(txt).not.toContain('Desactivar');
  });
});
