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
});
