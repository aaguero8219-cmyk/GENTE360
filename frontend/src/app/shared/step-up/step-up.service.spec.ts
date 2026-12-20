import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '@env/environment';
import { mensajeAccion } from '@core/api/errores-api';
import { StepUpCancelado, StepUpService } from './step-up.service';

const api = environment.apiBase;

describe('StepUpService', () => {
  let http: HttpTestingController;
  let svc: StepUpService;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    svc = TestBed.inject(StepUpService);
  });
  afterEach(() => http.verify());

  async function turno() { await new Promise((r) => setTimeout(r)); }

  /** Atiende el GET de modo y deja el dialogo abierto. */
  async function modoClave() {
    await turno();
    http.expectOne(`${api}/aprobaciones/config/step-up`).flush({ modo: 'Clave' });
    await turno();
  }

  it('Adjunta_headers_X-StepUp_en_el_POST', async () => {
    const p = svc.post('/permisos/5/aprobar', {});
    await modoClave();
    svc.solicitud()!.resolver({ metodo: 'clave', codigo: 'Secreta1' });
    await turno();
    const r = http.expectOne(`${api}/permisos/5/aprobar`);
    expect(r.request.headers.get('X-StepUp-Metodo')).toBe('clave');
    expect(r.request.headers.get('X-StepUp-Codigo')).toBe('Secreta1');
    r.flush({ ok: true });
    expect(await p).toEqual({ ok: true });
  });

  it('Reintenta_una_vez_ante_step_up_invalido', async () => {
    const p = svc.post('/permisos/5/aprobar', {});
    await modoClave();
    svc.solicitud()!.resolver({ metodo: 'clave', codigo: 'mala' });
    await turno();
    http.expectOne(`${api}/permisos/5/aprobar`).flush({ title: 'step_up_invalido' }, { status: 400, statusText: 'Bad Request' });
    await turno();
    expect(svc.solicitud()?.error).toContain('no es v');
    svc.solicitud()!.resolver({ metodo: 'clave', codigo: 'buena' });
    await turno();
    const r2 = http.expectOne(`${api}/permisos/5/aprobar`);
    expect(r2.request.headers.get('X-StepUp-Codigo')).toBe('buena');
    r2.flush({ ok: true });
    expect(await p).toEqual({ ok: true });
  });

  it('Cancelar_aborta_sin_llamar_al_API', async () => {
    const p = svc.post('/permisos/5/aprobar', {});
    await modoClave();
    svc.solicitud()!.resolver(null);
    await expect(p).rejects.toBeInstanceOf(StepUpCancelado);
    http.expectNone(`${api}/permisos/5/aprobar`);
  });

  it('Cancelar_no_produce_mensaje_de_error_(sin_banner)', async () => {
    const p = svc.post('/permisos/5/aprobar', {});
    await modoClave();
    svc.solicitud()!.resolver(null);
    const e = await p.catch((x) => x);
    expect(mensajeAccion(e, 'resolver')).toBe('');
    expect(mensajeAccion(new Error('x'), 'resolver')).not.toBe('');
  });
});
