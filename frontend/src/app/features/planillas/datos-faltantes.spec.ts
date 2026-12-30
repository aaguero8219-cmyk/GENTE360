import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { DatosFaltantesComponent } from './datos-faltantes';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { esperar, jwt } from './planillas.testing';

const url = `${environment.apiBase}/planillas/datos-faltantes`;
const alerta = { codigo: 'escala_sin_monto', severidad: 'Alerta', personaId: 4, persona: 'Beto Alfaro', mensaje: 'La escala no tiene monto aprobado.', referencia: null };
const bloquea = { codigo: 'sin_cuenta', severidad: 'Bloquea', personaId: 3, persona: 'Ana Mora', mensaje: 'Sin cuenta de pago vigente.', referencia: null };
const general = { codigo: 'sin_calendario', severidad: 'Bloquea', personaId: null, persona: null, mensaje: 'No hay calendario de pagos.', referencia: null };

describe('Datos faltantes de planilla', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(lista: unknown[]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos: ['planilla.ver'] }));
    const f = TestBed.createComponent(DatosFaltantesComponent);
    await f.whenStable();
    http.expectOne(url).flush(lista);
    await esperar(f);
    return f;
  }

  it('muestra_primero_los_que_bloquean_aunque_lleguen_despues', async () => {
    const f = await abrir([alerta, bloquea, general]);
    const t = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(t.indexOf('Bloquean el c\u00e1lculo')).toBeGreaterThan(-1);
    expect(t.indexOf('Bloquean el c\u00e1lculo')).toBeLessThan(t.indexOf('Alertas'));
    expect(t.indexOf('Sin cuenta de pago vigente')).toBeLessThan(t.indexOf('La escala no tiene monto aprobado'));
  });

  it('enlaza_a_la_persona_y_deja_sin_enlace_los_datos_de_la_institucion', async () => {
    const f = await abrir([bloquea, general]);
    const enlaces = [...(f.nativeElement as HTMLElement).querySelectorAll('a')].map((a) => a.getAttribute('href'));
    expect(enlaces).toContain('/planillas/personas?persona=3');
    expect(enlaces.length).toBe(1);
  });

  it('sin_faltantes_lo_dice', async () => {
    const f = await abrir([]);
    expect((f.nativeElement as HTMLElement).textContent).toContain('No hay datos faltantes');
  });

  it('no_dice_pagar', async () => {
    const f = await abrir([bloquea, alerta, general]);
    expect((f.nativeElement as HTMLElement).textContent).not.toMatch(/pagar/i);
  });
});
