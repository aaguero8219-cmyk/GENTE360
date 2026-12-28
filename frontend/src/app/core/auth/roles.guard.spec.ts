import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, UrlTree } from '@angular/router';
import { Autorizacion } from './autorizacion';
import { InstitucionActualService } from '@core/institucion/institucion-actual.service';
import { moduloGuard, permisoGuard } from './roles.guard';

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

describe('moduloGuard', () => {
  const correr = async (inicial: string[], alCargar?: string[]) => {
    const modulos = signal(inicial);
    const listo = async () => { await new Promise((r) => setTimeout(r)); if (alCargar) modulos.set(alCargar); };
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [{ provide: InstitucionActualService, useValue: { modulos, listo } }] });
    return TestBed.runInInjectionContext(() => moduloGuard('planillas')({} as never, {} as never)) as Promise<boolean | UrlTree>;
  };

  it('permite_con_el_modulo_activo', async () => {
    expect(await correr(['expediente', 'planillas'])).toBe(true);
  });

  it('redirige_a_inicio_con_el_modulo_inactivo', async () => {
    const r = await correr(['expediente']);
    expect(r instanceof UrlTree).toBe(true);
    expect(TestBed.inject(Router).serializeUrl(r as UrlTree)).toBe('/inicio');
  });

  it('espera_a_que_cargue_la_institucion_antes_de_decidir', async () => {
    // Al recargar la pagina la lista llega despues: no debe redirigir por la lista vacia inicial.
    expect(await correr([], ['planillas'])).toBe(true);
  });
});
