import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, provideRouter } from '@angular/router';
import { authGuard } from './auth.guard';
import { SesionStore } from './sesion.store';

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
    TestBed.inject(SesionStore).entrar('a.b.c');
    expect(ejecutar()).toBe(true);
  });
});
