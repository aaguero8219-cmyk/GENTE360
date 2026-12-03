import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Notificacion, NotificacionesApi } from '@core/api/notificaciones.api';
import { SesionStore } from '@core/auth/sesion.store';
import { MisNotificacionesComponent } from './mis-notificaciones';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}
const nota = (id: number, sev: 'Info' | 'Aviso' | 'Error', leida = false): Notificacion =>
  ({ id, tipo: 't', severidad: sev, titulo: `N${id}`, cuerpo: 'c', ruta: `/mis-vacaciones?x=${id}`, leida, fechaCreacion: '2026-12-01T10:00:00Z' });

describe('MisNotificaciones', () => {
  const pedidas: { solo: boolean; pagina: number }[] = [];
  const leidas: number[] = [];
  const apiMock = {
    listar: async (solo: boolean, pagina: number) => {
      pedidas.push({ solo, pagina });
      return { items: [nota(1, 'Info'), nota(2, 'Aviso'), nota(3, 'Error', true)], total: 25, pagina, tamano: 10 };
    },
    conteo: async () => ({ noLeidas: 2 }),
    marcarLeida: async (id: number) => { leidas.push(id); },
    leerTodas: async () => ({ marcadas: 2 }),
  };

  beforeEach(() => {
    localStorage.clear(); pedidas.length = 0; leidas.length = 0;
    TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: NotificacionesApi, useValue: apiMock }] });
  });
  afterEach(() => localStorage.clear());

  async function abrir() {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['x'] }));
    const f = TestBed.createComponent(MisNotificacionesComponent);
    await f.whenStable();
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  it('pinta_filas_con_badge_de_severidad', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelectorAll('tr.fila-notif').length).toBe(3);
    expect(el.querySelector('.badge.b-ok')?.textContent).toContain('Info');
    expect(el.querySelector('.badge.b-av')?.textContent).toContain('Aviso');
    expect(el.querySelector('.badge.b-er')?.textContent).toContain('Error');
  });

  it('pagina_y_pide_la_siguiente', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('#pag-info')?.textContent).toContain('P\u00e1gina 1 de 3');
    (el.querySelector('#pag-sig') as HTMLButtonElement).click();
    await f.whenStable();
    await new Promise((r) => setTimeout(r));
    f.detectChanges();
    expect(pedidas.at(-1)).toEqual({ solo: false, pagina: 2 });
    expect(el.querySelector('#pag-info')?.textContent).toContain('P\u00e1gina 2 de 3');
  });

  it('abrir_marca_leida_y_navega_a_la_ruta', async () => {
    const f = await abrir();
    const nav = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    (f.nativeElement.querySelector('.btn-abrir') as HTMLButtonElement).click();
    await f.whenStable();
    await new Promise((r) => setTimeout(r));
    expect(leidas).toEqual([1]);
    expect(nav).toHaveBeenCalledWith('/mis-vacaciones?x=1');
  });
});
