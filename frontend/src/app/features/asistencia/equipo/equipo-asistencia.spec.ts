import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EquipoAsistenciaComponent } from './equipo-asistencia';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const totales = (o: Partial<Record<string, number>> = {}) => ({ tardias: 0, salidasTempranas: 0, ausenciasJustificadas: 0, ausenciasInjustificadas: 0, marcasIncompletas: 0, diasFueraDelSitio: 0, ...o });
const dia = (fecha: string, estado: string, extra: object = {}) => ({
  fecha, diaSemana: 'Martes', estado, horaEntradaEfectiva: null, horaSalidaEfectiva: null, minutosTarde: null, minutosSalidaTemprana: null,
  cobertura: null, justificado: false, ubicacion: 'Sin', enVivo: false, marcas: [], ...extra,
});
/** Dos dias con snapshot (los dos primeros del rango pedido); el resto de las columnas queda sin dato. */
const equipo = (desde: string) => {
  const d2 = new Date(`${desde}T00:00:00Z`); d2.setUTCDate(d2.getUTCDate() + 1);
  return {
    items: [{
      personaId: 7, nombre: 'Ana Mora', unidadId: 3,
      dias: [
        dia(desde, 'Completo'),
        dia(d2.toISOString().slice(0, 10), 'Tardia', {
          justificado: true, ubicacion: 'Fuera', minutosTarde: 25, horaEntradaEfectiva: '07:55:00',
          marcas: [{ id: 1, tipo: 'Entrada', origen: 'Movil', momento: '2026-12-02T13:55:00Z', latitud: 9.9, longitud: -84.1, dentroDelSitio: false }],
        }),
      ],
      totales: totales({ tardias: 1, diasFueraDelSitio: 1 }),
    }],
    total: 1, pagina: 1, tamano: 20,
  };
};
const equipoSinJornadas = { items: [{ personaId: 7, nombre: 'Ana Mora', unidadId: 3, dias: [], totales: totales() }], total: 1, pagina: 1, tamano: 20 };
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

  async function abrir(datos?: (desde: string) => object) {
    const f = TestBed.createComponent(EquipoAsistenciaComponent);
    await f.whenStable();
    const e = http.expectOne(r => r.url.startsWith(`${api}/asistencia/equipo`));
    expect(e.request.method).toBe('GET');
    const q = new URL(e.request.urlWithParams, 'http://x').searchParams;
    const r = http.expectOne(`${api}/asistencia/reportes/resumen?desde=${q.get('desde')}&hasta=${q.get('hasta')}`);
    e.flush((datos ?? equipo)(q.get('desde')!));
    r.flush(resumen);
    await tick(f);
    f.detectChanges();
    return { f, desde: q.get('desde')!, hasta: q.get('hasta')! };
  }

  it('Muestra_la_grilla_del_rango_con_una_columna_por_dia_y_su_dia_de_semana', async () => {
    const { f } = await abrir();
    expect(el(f).textContent).toContain('Ana Mora');
    // 7 dias en el rango por defecto (hoy y los 6 anteriores); solo 2 tienen snapshot.
    expect(el(f).querySelectorAll('thead th.dia').length).toBe(7);
    expect(el(f).querySelectorAll('tbody tr.fila-persona td.celda').length).toBe(7);
    expect(el(f).querySelectorAll('tbody tr.fila-persona td.celda button').length).toBe(2);
    expect(el(f).textContent).toContain('Tard\u00eda');
    expect(el(f).querySelector('thead th.dia')!.textContent).toMatch(/Dom|Lun|Mar|Mi\u00e9|Jue|Vie|S\u00e1b/);
  });

  it('Pinta_la_leyenda_de_colores_y_los_totales_por_persona', async () => {
    const { f } = await abrir();
    const leyenda = el(f).querySelector('#leyenda')!.textContent!;
    expect(leyenda).toContain('Completo');
    expect(leyenda).toContain('Ausente injustificado');
    expect(leyenda).toContain('Feriado');
    const fila = el(f).querySelector('tbody tr.fila-persona')!;
    const tot = Array.from(fila.querySelectorAll('td.tot')).map(t => t.textContent!.trim());
    expect(tot).toEqual(['1', '0', '0', '0', '0']);
  });

  it('Una_celda_abre_el_detalle_con_marcas_ubicacion_estado_y_justificacion', async () => {
    const { f } = await abrir();
    expect(el(f).querySelector('#detalle')).toBeNull();
    const celdas = el(f).querySelectorAll<HTMLButtonElement>('tbody tr.fila-persona td.celda button');
    celdas[1].click();
    f.detectChanges();
    const d = el(f).querySelector('#detalle')!;
    expect(d).not.toBeNull();
    expect(d.textContent).toContain('Ana Mora');
    expect(d.textContent).toContain('Tard\u00eda');
    expect(d.querySelector('#detalle-justificacion')!.textContent).toContain('S\u00ed');
    expect(d.querySelector('#detalle-ubicacion')!.textContent).toContain('Fuera del sitio');
    expect(d.querySelectorAll('#detalle-marcas tbody tr').length).toBe(1);
    expect(d.querySelector('#detalle-marcas')!.textContent).toContain('Entrada');
    el(f).querySelector<HTMLButtonElement>('#cerrar-detalle')!.click();
    f.detectChanges();
    expect(el(f).querySelector('#detalle')).toBeNull();
  });

  it('Muestra_un_estado_vacio_guia_cuando_no_hay_jornadas_procesadas', async () => {
    const { f } = await abrir(() => equipoSinJornadas);
    const v = el(f).querySelector('#vacio')!;
    expect(v).not.toBeNull();
    expect(v.textContent).toContain('jornada');
    expect(el(f).querySelectorAll('tbody tr.fila-persona td.celda button').length).toBe(0);
  });

  it('Muestra_un_estado_vacio_guia_cuando_no_hay_personas', async () => {
    const { f } = await abrir(() => ({ items: [], total: 0, pagina: 1, tamano: 20 }));
    expect(el(f).querySelector('#vacio')!.textContent).toContain('No hay personas');
  });

  it('Pide_equipo_y_resumen_con_el_rango_y_la_unidad', async () => {
    const { f } = await abrir();
    poner(f, '#desde', '2026-12-01');
    poner(f, '#hasta', '2026-12-05');
    poner(f, '#unidad', '3');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const e = http.expectOne(`${api}/asistencia/equipo?desde=2026-12-01&hasta=2026-12-05&unidadId=3&pagina=1&tamano=20`);
    const r = http.expectOne(`${api}/asistencia/reportes/resumen?desde=2026-12-01&hasta=2026-12-05&unidadId=3`);
    e.flush(equipo('2026-12-01'));
    r.flush(resumen);
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelectorAll('thead th.dia').length).toBe(5);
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
