import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MisVacacionesComponent } from './mis-vacaciones';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const saldo = { periodos: [
  { anioOrdinal: 1, fechaInicio: '2025-01-01', fechaFin: '2025-12-31', cerrado: true, devengado: 12, consumido: 12, reintegrado: 0, disponible: 0 },
  { anioOrdinal: 2, fechaInicio: '2026-01-01', fechaFin: null, cerrado: false, devengado: 15, consumido: 5, reintegrado: 0, disponible: 10 }], totalDisponible: 10, reservado: 5, tienePrograma: true, solicitudes: [] };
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

  async function abrir(solicitudes: object[] = [sol(1)]) {
    const f = TestBed.createComponent(MisVacacionesComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/vacaciones/saldo`).flush(saldo);
    http.expectOne(`${api}/me/vacaciones`).flush(solicitudes);
    await tick(f);
    f.detectChanges();
    http.expectOne(r => r.url.startsWith(`${api}/vacaciones/config/feriados`)).flush([]);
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

  it('Muestra_el_desglose_por_periodos_con_el_en_curso_proporcional', async () => {
    const f = await abrir();
    const filas = [...el(f).querySelectorAll('#periodos tbody tr')];
    expect(filas.length).toBe(2);
    expect(filas[0].textContent).not.toContain('proporcional');
    expect(filas[1].textContent).toContain('proporcional');
  });

  it('Sin_dias_marcados_no_envia', async () => {
    const f = await abrir([]);
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('al menos un d\u00eda');
  });

  it('Crea_solicitud_propia_y_recarga', async () => {
    const f = await abrir([]);
    const libres = [...el(f).querySelectorAll<HTMLButtonElement>('.cal-d:not(:disabled)')];
    const [a, b] = [libres[0], libres[2]];
    a.click(); b.click(); b.click(); // a completo; b medio dia
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/me/vacaciones`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ dias: [{ fecha: a.dataset['fecha'], fraccion: 1 }, { fecha: b.dataset['fecha'], fraccion: 0.5 }] });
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

  const madreAprobada = { ...sol(4, 'Aprobada'), tipo: 'Madre', dias: [{ fecha: '2026-12-07', fraccion: 1 }, { fecha: '2026-12-08', fraccion: 0.5 }] };
  const poner = (s: HTMLSelectElement, v: string) => { s.value = v; s.dispatchEvent(new Event('change')); };

  it('Reintegro_solo_ofrece_madres_aprobadas', async () => {
    const f = await abrir([sol(1), { ...madreAprobada, id: 5, tipo: 'Hija', boletaMadreId: 4 }, madreAprobada]);
    expect(el(f).querySelectorAll('button[name="reintegrar"]').length).toBe(1);
    expect(el(f).textContent).toContain('Reintegro de #4');
  });

  it('Reintegro_envia_solo_los_dias_marcados_de_la_madre', async () => {
    const f = await abrir([madreAprobada]);
    el(f).querySelector<HTMLButtonElement>('button[name="reintegrar"]')!.click();
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelectorAll('g360-reintegro-dias select').length).toBe(2);
    poner(el(f).querySelector<HTMLSelectElement>('select[data-fecha="2026-12-08"]')!, '0.5');
    await tick(f);
    el(f).querySelector<HTMLFormElement>('g360-reintegro-dias form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/me/vacaciones/4/reintegro`);
    expect(post.request.body).toEqual({ dias: [{ fecha: '2026-12-08', fraccion: 0.5 }] });
    post.flush({ ...sol(6), tipo: 'Hija', boletaMadreId: 4 });
    await tick(f);
    http.expectOne(`${api}/me/vacaciones/saldo`).flush(saldo);
    http.expectOne(`${api}/me/vacaciones`).flush([madreAprobada]);
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('g360-reintegro-dias')).toBeNull();
    expect(el(f).textContent).toContain('reintegro fue registrado');
  });

  it('Reintegro_muestra_el_error_del_backend', async () => {
    const f = await abrir([madreAprobada]);
    el(f).querySelector<HTMLButtonElement>('button[name="reintegrar"]')!.click();
    await tick(f);
    f.detectChanges();
    poner(el(f).querySelector<HTMLSelectElement>('select[data-fecha="2026-12-07"]')!, '1');
    await tick(f);
    el(f).querySelector<HTMLFormElement>('g360-reintegro-dias form')!.dispatchEvent(new Event('submit'));
    http.expectOne(`${api}/me/vacaciones/4/reintegro`).flush({ error: 'El d\u00eda ya tiene reintegrado' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('g360-reintegro-dias [role="alert"]')!.textContent).toContain('ya tiene reintegrado');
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
