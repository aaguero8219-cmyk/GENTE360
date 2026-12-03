import { TestBed } from '@angular/core/testing';
import { Notificacion, NotificacionesApi } from '@core/api/notificaciones.api';
import { SesionStore } from '@core/auth/sesion.store';
import { NotificacionesStore } from './notificaciones.store';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}
const nota = (id: number, leida = false): Notificacion =>
  ({ id, tipo: 't', severidad: 'Info', titulo: `N${id}`, cuerpo: '', ruta: '/inicio', leida, fechaCreacion: '2026-12-01T10:00:00Z' });

describe('NotificacionesStore', () => {
  let noLeidas = 2;
  const leidas: number[] = [];
  let llamadasConteo = 0;
  const apiMock = {
    conteo: async () => { llamadasConteo++; return { noLeidas }; },
    listar: async () => ({ items: [nota(1), nota(2), nota(3, true)], total: 3, pagina: 1, tamano: 6 }),
    marcarLeida: async (id: number) => { leidas.push(id); },
    leerTodas: async () => ({ marcadas: 2 }),
  };

  beforeEach(() => {
    localStorage.clear();
    noLeidas = 2; leidas.length = 0; llamadasConteo = 0;
    TestBed.configureTestingModule({ providers: [{ provide: NotificacionesApi, useValue: apiMock }] });
  });
  afterEach(() => localStorage.clear());

  it('sin_sesion_no_consulta_ni_expone_conteo', async () => {
    const s = TestBed.inject(NotificacionesStore);
    await s.refrescar();
    expect(llamadasConteo).toBe(0);
    expect(s.noLeidas()).toBe(0);
  });

  it('refrescar_con_sesion_actualiza_conteo_y_recientes', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['x'] }));
    const s = TestBed.inject(NotificacionesStore);
    await s.refrescar();
    expect(s.noLeidas()).toBe(2);
    expect(s.recientes().length).toBe(3);
    noLeidas = 5;
    await s.refrescar();
    expect(s.noLeidas()).toBe(5);
  });

  it('marcarLeida_baja_el_conteo_y_marca_la_fila', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['x'] }));
    const s = TestBed.inject(NotificacionesStore);
    await s.refrescar();
    await s.marcarLeida(1);
    expect(leidas).toEqual([1]);
    expect(s.noLeidas()).toBe(1);
    expect(s.recientes().find((n) => n.id === 1)?.leida).toBe(true);
    await s.marcarLeida(3); // ya leida: no baja el conteo
    expect(s.noLeidas()).toBe(1);
  });

  it('cerrar_sesion_limpia_el_estado', async () => {
    const sesion = TestBed.inject(SesionStore);
    sesion.entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['x'] }));
    const s = TestBed.inject(NotificacionesStore);
    await s.refrescar();
    sesion.salir();
    TestBed.tick();
    expect(s.noLeidas()).toBe(0);
    expect(s.recientes()).toEqual([]);
  });
});
