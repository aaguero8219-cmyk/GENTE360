import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, provideRouter } from '@angular/router';
import { authGuard } from './auth.guard';
import { SesionStore } from './sesion.store';

const tokenValido = (expEn = 3600) => `e30.${btoa(JSON.stringify({ sub: 'u', exp: Math.floor(Date.now() / 1000) + expEn }))}.f`;

describe('authGuard', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
  });
  const ejecutar = () =>
    TestBed.runInInjectionContext(() => authGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot));

  it('Guard_sin_token_redirige_a_login', () => {
    const r = ejecutar();
    expect(r).toEqual(TestBed.inject(Router).createUrlTree(['/login']));
  });

  it('con token permite el paso', () => {
    TestBed.inject(SesionStore).entrar(tokenValido());
    expect(ejecutar()).toBe(true);
  });

  it('token basura redirige a login', () => {
    TestBed.inject(SesionStore).entrar('basura');
    expect(ejecutar()).toEqual(TestBed.inject(Router).createUrlTree(['/login']));
  });

  it('token vencido redirige a login', () => {
    TestBed.inject(SesionStore).entrar(tokenValido(-60));
    expect(ejecutar()).toEqual(TestBed.inject(Router).createUrlTree(['/login']));
  });
});
