import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { CambiarClaveComponent } from './cambiar-clave';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';

describe('CambiarClaveComponent', () => {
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

  async function abrir(nueva: string, confirmar: string) {
    const f = TestBed.createComponent(CambiarClaveComponent);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    poner(el, '#clave-actual', 'vieja');
    poner(el, '#clave-nueva', nueva);
    poner(el, '#clave-confirmar', confirmar);
    await f.whenStable();
    return { f, el };
  }

  it('envia la clave y entra con el token nuevo', async () => {
    const { f, el } = await abrir('NuevaClave123', 'NuevaClave123');
    enviar(el);
    const r = http.expectOne(`${environment.apiBase}/me/clave`);
    expect(r.request.body).toEqual({ claveActual: 'vieja', claveNueva: 'NuevaClave123' });
    r.flush({ token: 'tok.nuevo.x' });
    await f.whenStable();
    expect(TestBed.inject(SesionStore).token()).toBe('tok.nuevo.x');
    expect(nav).toHaveBeenCalledWith(['/']);
  });

  it('no envia si la confirmacion no coincide', async () => {
    const { f, el } = await abrir('NuevaClave123', 'otra');
    enviar(el);
    await f.whenStable();
    f.detectChanges();
    http.expectNone(`${environment.apiBase}/me/clave`);
    expect(el.querySelector('[role=alert]')).toBeTruthy();
  });

  it('un 400 muestra el error y no cierra la sesion', async () => {
    TestBed.inject(SesionStore).entrar('tok.viejo.x');
    const { f, el } = await abrir('NuevaClave123', 'NuevaClave123');
    enviar(el);
    http.expectOne(`${environment.apiBase}/me/clave`).flush({ error: 'La clave actual es incorrecta.' }, { status: 400, statusText: 'Bad Request' });
    await f.whenStable();
    f.detectChanges();
    expect(el.textContent).toContain('clave actual es incorrecta');
    expect(TestBed.inject(SesionStore).token()).toBe('tok.viejo.x');
  });

  it('Cerrar sesion limpia el token y va a /login', async () => {
    TestBed.inject(SesionStore).entrar('tok.viejo.x');
    const { el } = await abrir('', '');
    el.querySelector<HTMLElement>('#salir')!.click();
    expect(TestBed.inject(SesionStore).token()).toBeNull();
    expect(nav).toHaveBeenCalledWith(['/login']);
  });
});
