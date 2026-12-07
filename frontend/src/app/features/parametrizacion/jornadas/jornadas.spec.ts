import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { JornadasComponent } from './jornadas';
import { environment } from '@env/environment';

const api = environment.apiBase;
const C = `${api}/asistencia/config`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const DIAS = ['Lunes', 'Martes', 'Miercoles', 'Jueves', 'Viernes', 'Sabado', 'Domingo'];
const jornada = (id: number, nombre = 'Diurna') => ({
  id, nombre, codigo: 'D' + id, toleranciaEntradaMinutos: 10, toleranciaSalidaMinutos: 5, activo: true,
  dias: DIAS.map((d, i) => ({ diaSemana: d, esLaborable: i < 5, horaEntrada: '08:00:00', horaSalida: '17:00:00', inicioAlmuerzo: i < 5 ? '12:00:00' : null, finAlmuerzo: i < 5 ? '13:00:00' : null })),
});

describe('Jornadas', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const q = (f: { nativeElement: unknown }, s: string) => el(f).querySelector<HTMLInputElement>(s)!;
  function poner(f: { nativeElement: unknown }, sel: string, v: string) {
    const i = q(f, sel);
    i.value = v;
    i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
  }
  const enviar = (f: { nativeElement: unknown }, sel: string) => el(f).querySelector<HTMLFormElement>(sel)!.dispatchEvent(new Event('submit'));

  async function abrir(lista: object[] = [jornada(1)]) {
    const f = TestBed.createComponent(JornadasComponent);
    await f.whenStable();
    const r = http.expectOne(`${C}/jornadas`);
    expect(r.request.method).toBe('GET');
    r.flush(lista);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Lista_el_catalogo_de_jornadas', async () => {
    const f = await abrir([jornada(1), jornada(2, 'Nocturna')]);
    expect(el(f).querySelectorAll('#catalogo tbody tr').length).toBe(2);
    expect(el(f).textContent).toContain('Nocturna');
  });

  it('Crea_una_jornada_con_horario_por_dia', async () => {
    const f = await abrir([]);
    poner(f, '#nombre', 'Diurna');
    poner(f, '#codigo', 'DIU');
    poner(f, '#tol-entrada', '10');
    poner(f, '#tol-salida', '5');
    for (const d of ['Lunes', 'Martes']) {
      q(f, `#lab-${d}`).click();
      poner(f, `#ent-${d}`, '08:00');
      poner(f, `#sal-${d}`, '17:00');
    }
    poner(f, '#alm-ini-Lunes', '12:00');
    poner(f, '#alm-fin-Lunes', '13:00');
    f.detectChanges();
    enviar(f, 'form[name="jornada"]');
    const r = http.expectOne(`${C}/jornadas`);
    expect(r.request.method).toBe('POST');
    const b = r.request.body;
    expect(b.nombre).toBe('Diurna');
    expect(b.codigo).toBe('DIU');
    expect(b.toleranciaEntradaMinutos).toBe(10);
    expect(b.toleranciaSalidaMinutos).toBe(5);
    expect(b.dias.length).toBe(7);
    expect(b.dias[0]).toEqual({ diaSemana: 'Lunes', esLaborable: true, horaEntrada: '08:00', horaSalida: '17:00', inicioAlmuerzo: '12:00', finAlmuerzo: '13:00' });
    expect(b.dias[1]).toEqual({ diaSemana: 'Martes', esLaborable: true, horaEntrada: '08:00', horaSalida: '17:00', inicioAlmuerzo: null, finAlmuerzo: null });
    expect(b.dias[2].esLaborable).toBe(false);
    r.flush(jornada(5));
    await tick(f);
    http.expectOne(`${C}/jornadas`).flush([jornada(5)]);
    await tick(f);
  });

  it('Sin_dia_laborable_no_llama_al_API', async () => {
    const f = await abrir([]);
    poner(f, '#nombre', 'X');
    poner(f, '#codigo', 'X');
    enviar(f, 'form[name="jornada"]');
    await tick(f);
    f.detectChanges();
    http.expectNone(`${C}/jornadas`);
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
  });

  it('Edita_una_jornada_con_PUT_y_sin_codigo', async () => {
    const f = await abrir();
    q(f, 'button[name="editar"]').click();
    await tick(f);
    f.detectChanges();
    expect(q(f, '#nombre').value).toBe('Diurna');
    expect(q(f, '#ent-Lunes').value).toBe('08:00');
    poner(f, '#nombre', 'Diurna 2');
    poner(f, '#sal-Lunes', '16:00');
    enviar(f, 'form[name="jornada"]');
    const r = http.expectOne(`${C}/jornadas/1`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body.nombre).toBe('Diurna 2');
    expect(r.request.body.codigo).toBeUndefined();
    expect(r.request.body.activo).toBe(true);
    expect(r.request.body.dias[0].horaSalida).toBe('16:00');
    r.flush(jornada(1, 'Diurna 2'));
    await tick(f);
    http.expectOne(`${C}/jornadas`).flush([jornada(1, 'Diurna 2')]);
    await tick(f);
  });

  it('Asigna_una_jornada_a_una_persona', async () => {
    const f = await abrir();
    poner(f, '#asig-persona', '7');
    poner(f, '#asig-jornada', '1');
    poner(f, '#asig-desde', '2026-12-01');
    enviar(f, 'form[name="asignar"]');
    const r = http.expectOne(`${C}/personas/7/jornada`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ jornadaId: 1, vigenciaDesde: '2026-12-01', vigenciaHasta: null });
    r.flush({ id: 1, personaId: 7, jornadaId: 1, vigenciaDesde: '2026-12-01', vigenciaHasta: null });
    await tick(f);
  });

  it('Un_409_de_solapamiento_se_muestra', async () => {
    const f = await abrir();
    poner(f, '#asig-persona', '7');
    poner(f, '#asig-jornada', '1');
    poner(f, '#asig-desde', '2026-12-01');
    enviar(f, 'form[name="asignar"]');
    http.expectOne(`${C}/personas/7/jornada`).flush({ error: 'La persona ya tiene una jornada vigente que se solapa con ese rango.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')!.textContent).toContain('se solapa');
  });

  it('Termina_la_asignacion_vigente', async () => {
    const f = await abrir();
    poner(f, '#term-persona', '7');
    poner(f, '#term-hasta', '2026-12-31');
    enviar(f, 'form[name="terminar"]');
    const r = http.expectOne(`${C}/personas/7/jornada/terminar`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ hasta: '2026-12-31' });
    r.flush({ id: 1, personaId: 7, jornadaId: 1, vigenciaDesde: '2026-12-01', vigenciaHasta: '2026-12-31' });
    await tick(f);
  });

  it('Un_403_muestra_sin_permiso', async () => {
    const f = TestBed.createComponent(JornadasComponent);
    await f.whenStable();
    http.expectOne(`${C}/jornadas`).flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('No tiene permiso');
  });
});
