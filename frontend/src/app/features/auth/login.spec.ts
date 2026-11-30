import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { LoginComponent } from './login';
import { MfaComponent } from './mfa';
import { SesionStore } from '@core/auth/sesion.store';
import { AuthService } from '@core/auth/auth.service';
import { environment } from '@env/environment';

function jwt(p: object) { return `e30.${btoa(JSON.stringify(p))}.f`; }

describe('Pantallas de ingreso', () => {
  let http: HttpTestingController;
  let nav: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    nav = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  });
  afterEach(() => http.verify());

  function poner(el: HTMLElement, id: string, v: string) {
    const i = el.querySelector<HTMLInputElement>(id)!;
    i.value = v;
    i.dispatchEvent(new Event('input'));
  }
  const enviar = (el: HTMLElement) => el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

  async function abrirLogin() {
    const f = TestBed.createComponent(LoginComponent);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    poner(el, '#correo', 'a@b.cr');
    poner(el, '#contrasena', 'secreto');
    await f.whenStable();
    return { f, el };
  }

  it('login sin MFA guarda token y navega al inicio', async () => {
    const { f, el } = await abrirLogin();
    enviar(el);
    const r = http.expectOne(`${environment.apiBase}/auth/login`);
    expect(r.request.body).toEqual({ correo: 'a@b.cr', contrasena: 'secreto' });
    r.flush({ requiereMfa: false, token: jwt({ sub: 'u' }) });
    await f.whenStable();
    expect(TestBed.inject(SesionStore).token()).toBeTruthy();
    expect(nav).toHaveBeenCalledWith(['/']);
  });

  it('login con claim debe_cambiar_clave navega a /cambiar-clave', async () => {
    const { f, el } = await abrirLogin();
    enviar(el);
    http.expectOne(`${environment.apiBase}/auth/login`).flush({ requiereMfa: false, token: jwt({ sub: 'u', debe_cambiar_clave: true }) });
    await f.whenStable();
    expect(nav).toHaveBeenCalledWith(['/cambiar-clave']);
    expect(nav).not.toHaveBeenCalledWith(['/']);
  });

  it('login con MFA navega a /mfa sin guardar token', async () => {
    const { f, el } = await abrirLogin();
    poner(el, '#institucion', 'IFAM');
    enviar(el);
    const r = http.expectOne(`${environment.apiBase}/auth/login`);
    expect(r.request.body.codigoInstitucion).toBe('IFAM');
    r.flush({ requiereMfa: true, reto: 'R1' });
    await f.whenStable();
    expect(TestBed.inject(SesionStore).token()).toBeNull();
    expect(nav).toHaveBeenCalledWith(['/mfa']);
    expect(TestBed.inject(AuthService).retoPendiente()).toBe('R1');
  });

  it('Login_credenciales_invalidas_muestra_error', async () => {
    const { f, el } = await abrirLogin();
    enviar(el);
    http.expectOne(`${environment.apiBase}/auth/login`).flush({}, { status: 401, statusText: 'Unauthorized' });
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Credenciales o c\u00f3digo de instituci\u00f3n incorrectos');
    expect(nav).not.toHaveBeenCalled();
  });

  it('MFA confirma el codigo, guarda token y entra', async () => {
    TestBed.inject(AuthService).retoPendiente.set('R1');
    const f = TestBed.createComponent(MfaComponent);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    poner(el, '#codigo', '123456');
    enviar(el);
    const r = http.expectOne(`${environment.apiBase}/auth/mfa`);
    expect(r.request.body).toEqual({ reto: 'R1', codigo: '123456' });
    r.flush({ token: jwt({ sub: 'u' }) });
    await f.whenStable();
    expect(TestBed.inject(SesionStore).token()).toBeTruthy();
    expect(nav).toHaveBeenCalledWith(['/']);
  });

  it('MFA con codigo incorrecto muestra error', async () => {
    TestBed.inject(AuthService).retoPendiente.set('R1');
    const f = TestBed.createComponent(MfaComponent);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    poner(el, '#codigo', '000000');
    enviar(el);
    http.expectOne(`${environment.apiBase}/auth/mfa`).flush({}, { status: 401, statusText: 'Unauthorized' });
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('c\u00f3digo');
  });
});
