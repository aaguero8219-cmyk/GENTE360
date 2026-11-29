import { TestBed } from '@angular/core/testing';
import { Router, UrlTree } from '@angular/router';
import { Autorizacion } from './autorizacion';
import { permisoGuard } from './roles.guard';

describe('permisoGuard', () => {
  const correr = (permisos: string[]) => {
    TestBed.configureTestingModule({
      providers: [{ provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } }],
    });
    return TestBed.runInInjectionContext(() => permisoGuard('usuarios.ver')({} as never, {} as never));
  };

  it('permite_con_el_permiso', () => {
    expect(correr(['usuarios.ver'])).toBe(true);
  });

  it('redirige_a_inicio_sin_el_permiso', () => {
    const r = correr([]);
    expect(r instanceof UrlTree).toBe(true);
    expect(TestBed.inject(Router).serializeUrl(r as UrlTree)).toBe('/inicio');
  });
});
