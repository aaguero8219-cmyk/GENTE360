import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { UsuariosComponent } from './usuarios';
import { Autorizacion } from '@core/auth/autorizacion';
import { environment } from '@env/environment';

const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const url = (r: string) => `${environment.apiBase}${r}`;

const usuarios = [
  { id: 1, correo: 'ana@ifam.go.cr', nombre: 'Ana', activo: true, mfaHabilitado: true, personaId: 5, personaNombre: 'Ana Mora', roles: ['admin'] },
  { id: 2, correo: 'beto@ifam.go.cr', nombre: 'Beto', activo: true, mfaHabilitado: false, personaId: null, personaNombre: null, roles: [] },
];

describe('Usuarios', () => {
  let http: HttpTestingController;
  let puedeEditar = true;
  beforeEach(() => {
    puedeEditar = true;
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(),
        { provide: Autorizacion, useValue: { tienePermiso: (p: string) => p !== 'usuarios.editar' || puedeEditar } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('Usuarios_lista_correos_y_persona_ligada', async () => {
    const f = TestBed.createComponent(UsuariosComponent);
    await f.whenStable();
    const req = http.expectOne(url('/usuarios'));
    expect(req.request.method).toBe('GET');
    req.flush(usuarios);
    await tick(f);
    f.detectChanges();
    const txt = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(txt).toContain('ana@ifam.go.cr');
    expect(txt).toContain('beto@ifam.go.cr');
    expect(txt).toContain('Ana Mora');
  });

  it('Usuarios_asignar_persona_hace_PUT_con_el_body', async () => {
    const f = TestBed.createComponent(UsuariosComponent);
    await f.whenStable();
    http.expectOne(url('/usuarios')).flush(usuarios);
    await tick(f);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const botones = () => Array.from(el.querySelectorAll('button'));

    botones().find(b => b.textContent?.includes('Ligar'))!.click();
    f.detectChanges();
    const input = el.querySelector('input[type=search]') as HTMLInputElement;
    input.value = 'mora';
    input.dispatchEvent(new Event('input'));
    await new Promise(r => setTimeout(r, 350));
    const busq = http.expectOne(r => r.url.startsWith(url('/personas')));
    expect(busq.request.params.get('q') ?? busq.request.urlWithParams).toContain('mora');
    busq.flush({ items: [{ id: 9, nombre: 'Luis', primerApellido: 'Mora', numeroIdentificacion: '1-111', estado: 'Activo' }],
      total: 1, pagina: 1, tamano: 8 });
    await tick(f);
    f.detectChanges();

    botones().find(b => b.textContent?.includes('Luis Mora'))!.click();
    f.detectChanges();
    botones().find(b => b.textContent?.trim() === 'Guardar')!.click();
    const put = http.expectOne(url('/usuarios/2/persona'));
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ personaId: 9 });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await tick(f);
    http.expectOne(url('/usuarios')).flush(usuarios);
    await tick(f);
  });

  it('Usuarios_muestra_sin_permiso_ante_403', async () => {
    const f = TestBed.createComponent(UsuariosComponent);
    await f.whenStable();
    http.expectOne(url('/usuarios')).flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent ?? '').toContain('No tiene permiso');
  });

  it('Usuarios_sin_usuarios_editar_no_muestra_controles_de_escritura', async () => {
    puedeEditar = false;
    const f = TestBed.createComponent(UsuariosComponent);
    await f.whenStable();
    http.expectOne(url('/usuarios')).flush(usuarios);
    await tick(f);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('ana@ifam.go.cr');
    expect(el.querySelectorAll('button').length).toBe(0);
    expect(el.querySelector('input[type=search]')).toBeNull();
  });

  const roles = [
    { id: 1, nombre: 'admin', esAdmin: true, activo: true, permisos: [] },
    { id: 2, nombre: 'rrhh', esAdmin: false, activo: true, permisos: [] },
    { id: 3, nombre: 'viejo', esAdmin: false, activo: false, permisos: [] },
  ];
  const cargar = async () => {
    const f = TestBed.createComponent(UsuariosComponent);
    await f.whenStable();
    http.expectOne(url('/usuarios')).flush(usuarios);
    await tick(f);
    f.detectChanges();
    return f;
  };
  const boton = (f: { nativeElement: unknown }, texto: string, i = 0) =>
    Array.from((f.nativeElement as HTMLElement).querySelectorAll('button')).filter(b => b.textContent?.trim() === texto)[i]!;
  const campo = (f: { nativeElement: unknown }, sel: string) => (f.nativeElement as HTMLElement).querySelector(sel) as HTMLInputElement;

  it('Usuarios_crear_postea_el_body_y_muestra_la_clave_temporal', async () => {
    const f = await cargar();
    boton(f, 'Nuevo usuario').click();
    f.detectChanges();
    http.expectOne(url('/roles')).flush(roles);
    await tick(f);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).not.toContain('viejo');
    const c = campo(f, 'input[name=nu-correo]'); c.value = 'nuevo@ifam.go.cr'; c.dispatchEvent(new Event('input'));
    const n = campo(f, 'input[name=nu-nombre]'); n.value = 'Nuevo'; n.dispatchEvent(new Event('input'));
    const chk = campo(f, 'input[name=nu-rol-2]'); chk.checked = true; chk.dispatchEvent(new Event('change'));
    f.detectChanges();
    boton(f, 'Crear usuario').click();
    const post = http.expectOne(url('/usuarios'));
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ correo: 'nuevo@ifam.go.cr', nombre: 'Nuevo', rolIds: [2] });
    post.flush({ id: 9, claveTemporal: 'Tmp-1234' }, { status: 201, statusText: 'Created' });
    await tick(f);
    http.expectOne(url('/usuarios')).flush(usuarios);
    await tick(f);
    f.detectChanges();
    expect(el.textContent).toContain('Tmp-1234');
    expect(el.textContent).toContain('no se volver');
  });

  it('Usuarios_crear_con_correo_duplicado_muestra_mensaje_claro', async () => {
    const f = await cargar();
    boton(f, 'Nuevo usuario').click();
    f.detectChanges();
    http.expectOne(url('/roles')).flush(roles);
    await tick(f);
    const c = campo(f, 'input[name=nu-correo]'); c.value = 'ana@ifam.go.cr'; c.dispatchEvent(new Event('input'));
    const n = campo(f, 'input[name=nu-nombre]'); n.value = 'Ana'; n.dispatchEvent(new Event('input'));
    boton(f, 'Crear usuario').click();
    http.expectOne(url('/usuarios')).flush({}, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Ya existe un usuario con ese correo');
  });

  it('Usuarios_asignar_roles_postea_los_rolIds_elegidos', async () => {
    const f = await cargar();
    boton(f, 'Roles', 1).click();
    http.expectOne(url('/roles')).flush(roles);
    await tick(f);
    f.detectChanges();
    const chk = campo(f, 'input[name=rol-2]'); chk.checked = true; chk.dispatchEvent(new Event('change'));
    f.detectChanges();
    boton(f, 'Guardar roles').click();
    const put = http.expectOne(url('/usuarios/2/roles'));
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ rolIds: [2] });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await tick(f);
    http.expectOne(url('/usuarios')).flush(usuarios);
    await tick(f);
  });

  it('Usuarios_asignar_roles_sin_admin_muestra_el_conflicto', async () => {
    const f = await cargar();
    boton(f, 'Roles', 0).click();
    http.expectOne(url('/roles')).flush(roles);
    await tick(f);
    f.detectChanges();
    expect(campo(f, 'input[name=rol-1]').checked).toBe(true);
    boton(f, 'Guardar roles').click();
    http.expectOne(url('/usuarios/1/roles')).flush({ error: 'Debe quedar al menos un administrador.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent).toContain('al menos un administrador');
  });

  it('Usuarios_restablecer_clave_muestra_la_nueva_clave', async () => {
    const f = await cargar();
    boton(f, 'Restablecer clave', 1).click();
    const post = http.expectOne(url('/usuarios/2/reset-clave'));
    expect(post.request.method).toBe('POST');
    post.flush({ claveTemporal: 'Nueva-777' });
    await tick(f);
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Nueva-777');
  });

  it('Usuarios_desactivar_postea_nombre_y_activo', async () => {
    const f = await cargar();
    boton(f, 'Desactivar', 1).click();
    const put = http.expectOne(url('/usuarios/2'));
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ nombre: 'Beto', activo: false });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await tick(f);
    http.expectOne(url('/usuarios')).flush(usuarios);
    await tick(f);
  });

  it('Usuarios_editar_nombre_postea_el_nuevo_nombre', async () => {
    const f = await cargar();
    boton(f, 'Editar', 1).click();
    f.detectChanges();
    const n = campo(f, 'input[aria-label=Nombre]'); n.value = 'Alberto'; n.dispatchEvent(new Event('input'));
    f.detectChanges();
    boton(f, 'Guardar').click();
    const put = http.expectOne(url('/usuarios/2'));
    expect(put.request.body).toEqual({ nombre: 'Alberto', activo: true });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await tick(f);
    http.expectOne(url('/usuarios')).flush(usuarios);
    await tick(f);
  });

  it('Usuarios_roles_si_falla_la_carga_no_permite_guardar_ni_borra_roles', async () => {
    const f = await cargar();
    boton(f, 'Roles', 0).click();
    http.expectOne(url('/roles')).flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent).toContain('No tiene permiso para consultar los roles');
    const guardar = boton(f, 'Guardar roles') as HTMLButtonElement;
    expect(guardar.disabled).toBe(true);
    guardar.click();
    http.expectNone(url('/usuarios/1/roles'));
  });

  it('Usuarios_roles_inactivos_se_avisan_en_el_panel', async () => {
    const f = TestBed.createComponent(UsuariosComponent);
    await f.whenStable();
    http.expectOne(url('/usuarios')).flush([{ ...usuarios[1], roles: ['rrhh', 'viejo'] }]);
    await tick(f);
    f.detectChanges();
    boton(f, 'Roles').click();
    http.expectOne(url('/roles')).flush(roles);
    await tick(f);
    f.detectChanges();
    const txt = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(txt).toContain('Roles inactivos que se quitar');
    expect(txt).toContain('viejo');
  });
});
