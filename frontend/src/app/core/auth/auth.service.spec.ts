import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AuthService } from './auth.service';
import { SesionStore } from './sesion.store';
import { environment } from '@env/environment';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
  return `${b64({ alg: 'HS256' })}.${b64(payload)}.firma`;
}

describe('AuthService / SesionStore', () => {
  let http: HttpTestingController;
  let auth: AuthService;
  let sesion: SesionStore;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    sesion = TestBed.inject(SesionStore);
  });
  afterEach(() => http.verify());

  it('decodifica debeCambiarClave solo cuando el claim es verdadero', () => {
    sesion.entrar(jwt({ sub: 'u1', role: 'Admin', debe_cambiar_clave: true }));
    expect(sesion.usuario()?.debeCambiarClave).toBe(true);
    expect(sesion.debeCambiarClave()).toBe(true);
    sesion.entrar(jwt({ sub: 'u1', role: 'Admin', debe_cambiar_clave: false }));
    expect(sesion.usuario()).toEqual({ sub: 'u1', institucionId: null, roles: ['Admin'] });
    expect(sesion.debeCambiarClave()).toBe(false);
  });

  it('Login_correcto_sin_mfa_guarda_token_y_navega', async () => {
    const token = jwt({ sub: 'u1', institucion_id: 'i9', role: ['Admin', 'RRHH'] });
    const p = auth.login('a@b.cr', 'x', 'IFAM');
    const r = http.expectOne(`${environment.apiBase}/auth/login`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ correo: 'a@b.cr', contrasena: 'x', codigoInstitucion: 'IFAM' });
    r.flush({ requiereMfa: false, token });
    const res = await p;
    expect(res.requiereMfa).toBe(false);
    expect(sesion.token()).toBe(token);
    expect(localStorage.getItem('g360_token')).toBe(token);
    expect(sesion.usuario()).toEqual({ sub: 'u1', institucionId: 'i9', roles: ['Admin', 'RRHH'] });
  });

  it('Login_con_mfa_no_guarda_token_hasta_confirmar', async () => {
    const p = auth.login('a@b.cr', 'x');
    http.expectOne(`${environment.apiBase}/auth/login`).flush({ requiereMfa: true, reto: 'R1' });
    const res = await p;
    expect(res).toEqual({ requiereMfa: true, reto: 'R1' });
    expect(sesion.token()).toBeNull();
    expect(localStorage.getItem('g360_token')).toBeNull();

    const token = jwt({ sub: 'u1', role: 'Admin' });
    const p2 = auth.confirmarMfa('R1', '123456');
    const r = http.expectOne(`${environment.apiBase}/auth/mfa`);
    expect(r.request.body).toEqual({ reto: 'R1', codigo: '123456' });
    r.flush({ token });
    await p2;
    expect(sesion.token()).toBe(token);
    expect(sesion.usuario()).toEqual({ sub: 'u1', institucionId: null, roles: ['Admin'] });
  });

  it('salir limpia token y almacenamiento', () => {
    sesion.entrar(jwt({ sub: 'u1' }));
    sesion.salir();
    expect(sesion.token()).toBeNull();
    expect(sesion.usuario()).toBeNull();
    expect(localStorage.getItem('g360_token')).toBeNull();
  });

  it('token mal formado no revienta: usuario nulo', () => {
    sesion.entrar('basura');
    expect(sesion.usuario()).toBeNull();
  });
});
