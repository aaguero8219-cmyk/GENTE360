import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { cambioClaveGuard } from './cambio-clave.guard';
import { SesionStore } from './sesion.store';

function jwt(p: object) { return `e30.${btoa(JSON.stringify(p))}.f`; }

describe('cambioClaveGuard', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
  });
  const correr = () => TestBed.runInInjectionContext(() => cambioClaveGuard({} as never, {} as never));

  it('redirige a /cambiar-clave cuando debe cambiarla', () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', debe_cambiar_clave: true }));
    const r = correr();
    expect(r instanceof UrlTree).toBe(true);
    expect(TestBed.inject(Router).serializeUrl(r as UrlTree)).toBe('/cambiar-clave');
  });

  it('deja pasar si no debe cambiarla', () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1' }));
    expect(correr()).toBe(true);
  });
});
