import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MarcarComponent } from './marcar';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const dia = (estado: string) => ({ fecha: '2026-12-07', estado, horaEntradaEfectiva: null, horaSalidaEfectiva: null });
const marca = (id: number, tipo: string) => ({ id, personaId: 7, fecha: '2026-12-07', momento: '2026-12-07T14:00:00Z', tipo, origen: 'Web' });

describe('Marcar', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    // Geolocalizacion denegada: la marca sigue sin ubicacion (determinista).
    Object.defineProperty(navigator, 'geolocation', { configurable: true,
      value: { getCurrentPosition: (_ok: unknown, err: () => void) => err() } });
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const hoyReq = () => http.expectOne(r => r.urlWithParams.startsWith(`${api}/me/asistencia?desde=`));

  async function abrir(estado = 'EnCurso', marcas: object[] = []) {
    const f = TestBed.createComponent(MarcarComponent);
    await f.whenStable();
    hoyReq().flush({ dias: [dia(estado)], marcas });
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Refleja_el_estado_del_dia_y_las_marcas', async () => {
    const f = await abrir('EnCurso', [marca(1, 'Entrada')]);
    expect(el(f).textContent).toContain('En curso');
    expect(el(f).querySelectorAll('li.marca').length).toBe(1);
  });

  it('Emite_Entrada_con_origen_Web', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="entrada"]')!.click();
    await tick(f);
    const r = http.expectOne(`${api}/me/asistencia/marcas`);
    expect(r.request.body).toEqual({ tipo: 'Entrada', origen: 'Web' });
    r.flush(marca(2, 'Entrada'));
    await tick(f);
    hoyReq().flush({ dias: [dia('EnCurso')], marcas: [marca(2, 'Entrada')] });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Marca registrada');
  });

  it('Emite_Salida', async () => {
    const f = await abrir('EnCurso', [marca(1, 'Entrada')]);
    el(f).querySelector<HTMLButtonElement>('button[name="salida"]')!.click();
    await tick(f);
    const r = http.expectOne(`${api}/me/asistencia/marcas`);
    expect(r.request.body).toEqual({ tipo: 'Salida', origen: 'Web' });
    r.flush(marca(3, 'Salida'));
    await tick(f);
    hoyReq().flush({ dias: [dia('Completo')], marcas: [marca(1, 'Entrada'), marca(3, 'Salida')] });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Completo');
  });

  it('Muestra_el_error_si_la_marca_falla', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="entrada"]')!.click();
    await tick(f);
    http.expectOne(`${api}/me/asistencia/marcas`).flush({ error: 'Sin funcionario' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')!.textContent).toContain('Sin funcionario');
  });
});
