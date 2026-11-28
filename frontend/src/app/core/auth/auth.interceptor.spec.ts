import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { authInterceptor } from './auth.interceptor';
import { SesionStore } from './sesion.store';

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
    cliente.get('/api/algo').subscribe({ error: (e) => (error = e) });
    const r = http.expectOne('/api/algo');
    expect(r.request.headers.get('Authorization')).toBe('Bearer tok.en.x');
    r.flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(error).toBeTruthy();
    expect(sesion.token()).toBeNull();
    expect(nav).toHaveBeenCalledWith(['/login']);
  });

  it('sin token no agrega Authorization', () => {
    cliente.get('/api/algo').subscribe();
    const r = http.expectOne('/api/algo');
    expect(r.request.headers.has('Authorization')).toBe(false);
    r.flush({});
  });

  it('401 en /auth/* no cierra sesion ni redirige (sin bucles)', () => {
    const nav = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    sesion.entrar('tok.en.x');
    cliente.post('https://api/auth/login', {}).subscribe({ error: () => {} });
    http.expectOne('https://api/auth/login').flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(sesion.token()).toBe('tok.en.x');
    expect(nav).not.toHaveBeenCalled();
  });
});
