import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MisVacacionesComponent } from './mis-vacaciones';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const saldo = { periodos: [{ anioOrdinal: 1, fechaInicio: '2026-01-01', fechaFin: null, cerrado: false, devengado: 15, consumido: 5, reintegrado: 0, disponible: 10 }], totalDisponible: 10, reservado: 5, tienePrograma: true, solicitudes: [] };
const sol = (id: number, estado = 'Solicitada') => ({
  id, personaId: 7, fechaDesde: '2026-12-07', fechaHasta: '2026-12-11', diasHabiles: 5, estado, observacion: null,
});

describe('MisVacaciones', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

  async function abrir(solicitudes = [sol(1)]) {
    const f = TestBed.createComponent(MisVacacionesComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/vacaciones/saldo`).flush(saldo);
    http.expectOne(`${api}/me/vacaciones`).flush(solicitudes);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Carga_saldo_y_solicitudes', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('Disponible');
    expect(el(f).querySelector('#disponible')!.textContent).toContain('10');
    expect(el(f).querySelectorAll('table:not(#periodos) tbody tr').length).toBe(1);
  });

  it('Crea_solicitud_propia_y_recarga', async () => {
    const f = await abrir([]);
    const desde = el(f).querySelector<HTMLInputElement>('#desde')!;
    const hasta = el(f).querySelector<HTMLInputElement>('#hasta')!;
    desde.value = '2026-12-07'; desde.dispatchEvent(new Event('input'));
    hasta.value = '2026-12-11'; hasta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/me/vacaciones`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ dias: ['2026-12-07', '2026-12-08', '2026-12-09', '2026-12-10', '2026-12-11'].map(fecha => ({ fecha, fraccion: 1 })) });
    post.flush(sol(2));
    await tick(f);
    http.expectOne(`${api}/me/vacaciones/saldo`).flush(saldo);
    http.expectOne(`${api}/me/vacaciones`).flush([sol(2)]);
    await tick(f);
  });

  it('Cancelar_envia_post_y_recarga', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="cancelar"]')!.click();
    const post = http.expectOne(`${api}/me/vacaciones/1/cancelar`);
    expect(post.request.method).toBe('POST');
    post.flush(sol(1, 'Cancelada'));
    await tick(f);
    http.expectOne(`${api}/me/vacaciones/saldo`).flush(saldo);
    http.expectOne(`${api}/me/vacaciones`).flush([]);
    await tick(f);
  });

  it('Sin_persona_ligada_409_muestra_mensaje_amistoso', async () => {
    const f = TestBed.createComponent(MisVacacionesComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/vacaciones/saldo`).flush({ error: 'x' }, { status: 409, statusText: 'Conflict' });
    http.expectOne(`${api}/me/vacaciones`).flush({ error: 'x' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('no est\u00e1 ligado a un funcionario');
    expect(el(f).querySelector('form')).toBeNull();
  });
});
