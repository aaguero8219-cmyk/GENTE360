import { TestBed } from '@angular/core/testing';
import { Autorizacion } from './autorizacion';
import { SesionStore } from './sesion.store';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

describe('Autorizacion.tienePermiso', () => {
  beforeEach(() => { localStorage.clear(); });
  afterEach(() => localStorage.clear());

  function con(token: object): Autorizacion {
    TestBed.inject(SesionStore).entrar(jwt(token));
    return TestBed.inject(Autorizacion);
  }

  it('true si el claim permisos contiene el permiso', () => {
    const a = con({ sub: 'u', institucion_id: 'i1', role: ['consulta'], permisos: ['catalogos.editar'] });
    expect(a.tienePermiso('catalogos.editar')).toBe(true);
    expect(a.tienePermiso('personas.ver')).toBe(false);
  });

  it('el marcador * (admin) concede todo', () => {
    const a = con({ sub: 'u', institucion_id: 'i1', role: ['admin'], permisos: ['*'] });
    expect(a.tienePermiso('catalogos.editar')).toBe(true);
  });

  it('un claim presente manda sobre el rol (rol admin sin el permiso no basta)', () => {
    const a = con({ sub: 'u', institucion_id: 'i1', role: ['admin'], permisos: ['personas.ver'] });
    expect(a.tienePermiso('catalogos.editar')).toBe(false);
  });

  it('sin claim (token antiguo) cae al comportamiento por rol admin', () => {
    expect(con({ sub: 'u', institucion_id: 'i1', role: ['admin'] }).tienePermiso('catalogos.editar')).toBe(true);
    TestBed.resetTestingModule();
    expect(con({ sub: 'u', institucion_id: 'i1', role: ['consulta'] }).tienePermiso('catalogos.editar')).toBe(false);
  });

  it('sin sesion o sin institucion no hay permisos de UI', () => {
    expect(TestBed.inject(Autorizacion).tienePermiso('catalogos.editar')).toBe(false);
  });
});
