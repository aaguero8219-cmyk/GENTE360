import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { environment } from '@env/environment';
import { authInterceptor } from './auth.interceptor';
import { SesionStore } from './sesion.store';

const API = `${environment.apiBase}/api/algo`;

describe('authInterceptor', () => {
  let http: HttpTestingController;
  let cliente: HttpClient;
  let sesion: SesionStore;
  let router: Router;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    cliente = TestBed.inject(HttpClient);
    sesion = TestBed.inject(SesionStore);
    router = TestBed.inject(Router);
  });
  afterEach(() => http.verify());

  it('Interceptor_agrega_bearer_y_en_401_cierra_sesion_y_redirige', () => {
    const nav = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    sesion.entrar('tok.en.x');
    let error: unknown;
    cliente.get(API).subscribe({ error: (e) => (error = e) });
    const r = http.expectOne(API);
    expect(r.request.headers.get('Authorization')).toBe('Bearer tok.en.x');
    r.flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(error).toBeTruthy();
    expect(sesion.token()).toBeNull();
    expect(nav).toHaveBeenCalledWith(['/login']);
  });

  it('409 cambio_clave_requerido lleva a /cambiar-clave sin cerrar sesion', () => {
    const nav = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    sesion.entrar('tok.en.x');
    cliente.get(API).subscribe({ error: () => {} });
    http.expectOne(API).flush({ code: 'cambio_clave_requerido' }, { status: 409, statusText: 'Conflict' });
    expect(sesion.token()).toBe('tok.en.x');
    expect(nav).toHaveBeenCalledWith(['/cambiar-clave']);
  });

  it('un 409 sin el codigo de cambio de clave no redirige ni cierra sesion', () => {
    const nav = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    sesion.entrar('tok.en.x');
    cliente.get(API).subscribe({ error: () => {} });
    http.expectOne(API).flush({ code: 'otro' }, { status: 409, statusText: 'Conflict' });
    cliente.get(API).subscribe({ error: () => {} });
    http.expectOne(API).flush({}, { status: 409, statusText: 'Conflict' });
    expect(sesion.token()).toBe('tok.en.x');
    expect(nav).not.toHaveBeenCalled();
  });

  it('409 en /me/clave no redirige', () => {
    const nav = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    sesion.entrar('tok.en.x');
    const url = `${environment.apiBase}/me/clave`;
    cliente.post(url, {}).subscribe({ error: () => {} });
    http.expectOne(url).flush({ code: 'cambio_clave_requerido' }, { status: 409, statusText: 'Conflict' });
    expect(nav).not.toHaveBeenCalled();
  });

  it('sin token no agrega Authorization', () => {
    cliente.get(API).subscribe();
    const r = http.expectOne(API);
    expect(r.request.headers.has('Authorization')).toBe(false);
    r.flush({});
  });

  it('401 en /auth/* no cierra sesion ni redirige (sin bucles)', () => {
    const nav = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    sesion.entrar('tok.en.x');
    cliente.post(`${environment.apiBase}/auth/login`, {}).subscribe({ error: () => {} });
    http.expectOne(`${environment.apiBase}/auth/login`).flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(sesion.token()).toBe('tok.en.x');
    expect(nav).not.toHaveBeenCalled();
  });

  it('no envia el Bearer a otros origenes ni a /auth/*', () => {
    sesion.entrar('tok.en.x');
    cliente.get('https://cdn.externo.com/x.js').subscribe();
    const r1 = http.expectOne('https://cdn.externo.com/x.js');
    expect(r1.request.headers.has('Authorization')).toBe(false);
    r1.flush({});
    cliente.post(`${environment.apiBase}/auth/login`, {}).subscribe();
    const r2 = http.expectOne(`${environment.apiBase}/auth/login`);
    expect(r2.request.headers.has('Authorization')).toBe(false);
    r2.flush({});
  });

  it('un 500 NO cierra la sesion', () => {
    const nav = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    sesion.entrar('tok.en.x');
    cliente.get(API).subscribe({ error: () => {} });
    http.expectOne(API).flush({}, { status: 500, statusText: 'Server Error' });
    expect(sesion.token()).toBe('tok.en.x');
    expect(nav).not.toHaveBeenCalled();
  });

  it('el 401 limpia el reto pendiente', () => {
    vi.spyOn(router, 'navigate').mockResolvedValue(true);
    sesion.entrar('tok.en.x');
    sesion.retoPendiente.set('R1');
    cliente.get(API).subscribe({ error: () => {} });
    http.expectOne(API).flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(sesion.retoPendiente()).toBeNull();
  });
});
