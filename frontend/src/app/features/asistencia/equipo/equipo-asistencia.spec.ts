import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EquipoAsistenciaComponent } from './equipo-asistencia';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const dia = (fecha: string, estado: string) => ({ fecha, estado, horaEntradaEfectiva: null, horaSalidaEfectiva: null, minutosTarde: null, minutosSalidaTemprana: null, cobertura: null });
const equipo = {
  items: [{ personaId: 7, nombre: 'Ana Mora', unidadId: 3, dias: [dia('2026-12-01', 'Completo'), dia('2026-12-02', 'Tardia')] }],
  total: 1, pagina: 1, tamano: 20,
};
const resumen = {
  desde: '2026-12-01', hasta: '2026-12-02',
  personas: [{ personaId: 7, nombre: 'Ana Mora', unidadId: 3, tardias: 1, salidasTempranas: 0, ausenciasJustificadas: 0, ausenciasInjustificadas: 2, marcasIncompletas: 0 }],
  unidades: [{ unidadId: 3, personas: 1, tardias: 1, salidasTempranas: 0, ausenciasJustificadas: 0, ausenciasInjustificadas: 2, marcasIncompletas: 0 }],
};

describe('EquipoAsistencia', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  function poner(f: { nativeElement: unknown }, sel: string, v: string) {
    const i = el(f).querySelector<HTMLInputElement>(sel)!;
    i.value = v;
    i.dispatchEvent(new Event('input'));
  }

  async function abrir() {
    const f = TestBed.createComponent(EquipoAsistenciaComponent);
    await f.whenStable();
    const e = http.expectOne(r => r.url.startsWith(`${api}/asistencia/equipo`));
    expect(e.request.method).toBe('GET');
    const q = new URL(e.request.urlWithParams, 'http://x').searchParams;
    const r = http.expectOne(`${api}/asistencia/reportes/resumen?desde=${q.get('desde')}&hasta=${q.get('hasta')}`);
    e.flush(equipo);
    r.flush(resumen);
    await tick(f);
    f.detectChanges();
    return { f, desde: q.get('desde')!, hasta: q.get('hasta')! };
  }

  it('Muestra_la_grilla_del_rango_con_una_columna_por_dia', async () => {
    const { f } = await abrir();
    expect(el(f).textContent).toContain('Ana Mora');
    expect(el(f).querySelectorAll('thead th.dia').length).toBe(2);
    expect(el(f).querySelectorAll('tbody tr.fila-persona td.celda').length).toBe(2);
    expect(el(f).textContent).toContain('Tard\u00eda');
  });

  it('Pide_equipo_y_resumen_con_el_rango_y_la_unidad', async () => {
    const { f } = await abrir();
    poner(f, '#desde', '2026-12-01');
    poner(f, '#hasta', '2026-12-05');
    poner(f, '#unidad', '3');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const e = http.expectOne(`${api}/asistencia/equipo?desde=2026-12-01&hasta=2026-12-05&unidadId=3&pagina=1&tamano=20`);
    const r = http.expectOne(`${api}/asistencia/reportes/resumen?desde=2026-12-01&hasta=2026-12-05&unidadId=3`);
    e.flush(equipo);
    r.flush(resumen);
    await tick(f);
  });

  it('Muestra_el_resumen_por_persona_y_por_unidad', async () => {
    const { f } = await abrir();
    const t = el(f).querySelector('#resumen')!.textContent!;
    expect(t).toContain('Ana Mora');
    expect(el(f).querySelectorAll('#resumen tbody tr').length).toBe(2);
  });

  it('Un_rango_invertido_no_llama_al_API', async () => {
    const { f } = await abrir();
    poner(f, '#desde', '2026-12-10');
    poner(f, '#hasta', '2026-12-01');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
  });

  it('Un_403_muestra_sin_permiso', async () => {
    const f = TestBed.createComponent(EquipoAsistenciaComponent);
    await f.whenStable();
    http.expectOne(r => r.url.startsWith(`${api}/asistencia/equipo`)).flush({}, { status: 403, statusText: 'Forbidden' });
    http.expectOne(r => r.url.startsWith(`${api}/asistencia/reportes/resumen`)).flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('No tiene permiso');
  });
});
