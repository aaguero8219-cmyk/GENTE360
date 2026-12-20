import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute } from '@angular/router';
import { ColectivasVacacionesComponent } from './colectivas-vacaciones';
import { VacacionesColectivasApi } from '@core/api/vacaciones.api';
import { PersonasApi } from '@core/api/personas.api';

const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const persona = (id: number, nombre: string) => ({ id, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-000' + id, nombre, primerApellido: 'Mora', estado: 'Activo', fechaIngreso: '2020-01-01', fechaBaseAntiguedad: '2020-01-01' });
const detalle = (estado: string, extra = {}) => ({
  id: 7, nombre: 'Cierre de fin de a\u00f1o', estado, generadoPor: 1, fechaCreacion: '2026-12-01T10:00:00Z',
  tramos: [{ fechaDesde: '2026-12-24', fechaHasta: '2026-12-31' }], personaIds: [10, 11],
  boletas: [{ id: 1, personaId: 10, personaNombre: 'Ana Mora', fechaDesde: '2026-12-24', fechaHasta: '2026-12-31', diasHabiles: 5, estado: 'Solicitada' }],
  excluidos: [], ...extra,
});
const resumen = (estado: string) => ({ id: 7, nombre: 'Cierre', estado, generadoPor: 1, fechaCreacion: '2026-12-01T10:00:00Z', funcionarios: 2, tramos: [{ fechaDesde: '2026-12-24', fechaHasta: '2026-12-31' }] });

describe('ColectivasVacaciones', () => {
  const llamadas: { m: string; args: unknown[] }[] = [];
  let falla: HttpErrorResponse | null = null;

  const api = {
    listar: async () => [resumen('Solicitado')],
    detalle: async () => detalle('Solicitado'),
    generar: async (...args: unknown[]) => { llamadas.push({ m: 'generar', args }); return detalle('Borrador'); },
    solicitar: async (...args: unknown[]) => { llamadas.push({ m: 'solicitar', args }); return { estado: 'Solicitado', generadas: detalle('Solicitado').boletas, excluidos: [{ personaId: 11, motivo: 'La persona no est\u00e1 activa.' }] }; },
    aprobar: async (...args: unknown[]) => { llamadas.push({ m: 'aprobar', args }); if (falla) throw falla; return detalle('Aprobado'); },
    rechazar: async (...args: unknown[]) => { llamadas.push({ m: 'rechazar', args }); return detalle('Rechazado'); },
  };

  function montar(modo: 'generar' | 'aprobar') {
    TestBed.configureTestingModule({
      providers: [proveerStepUpDirecto(), 
        { provide: VacacionesColectivasApi, useValue: api },
        { provide: PersonasApi, useValue: { listar: async () => ({ items: [persona(10, 'Ana'), persona(11, 'Luis')], total: 2, pagina: 1, tamano: 50 }) } },
        { provide: ActivatedRoute, useValue: { snapshot: { data: { modo } } } },
      ],
    });
    return TestBed.createComponent(ColectivasVacacionesComponent);
  }
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const btn = (f: { nativeElement: unknown }, name: string) => el(f).querySelector(`button[name="${name}"]`) as HTMLButtonElement;
  const poner = async (f: { whenStable(): Promise<unknown>; detectChanges(): void }, selector: string, valor: string) => {
    const i = (f as unknown as { nativeElement: HTMLElement }).nativeElement.querySelector(selector) as HTMLInputElement;
    i.value = valor; i.dispatchEvent(new Event('input')); await tick(f); f.detectChanges();
  };

  beforeEach(() => { llamadas.length = 0; falla = null; });

  it('Generar_arma_el_payload_con_nombre_tramos_y_funcionarios', async () => {
    const f = montar('generar');
    await tick(f); f.detectChanges(); await tick(f); f.detectChanges();
    await poner(f, '#col-nombre', 'Cierre de fin de a\u00f1o');
    await poner(f, 'input[aria-label="Desde"]', '2026-12-24');
    await poner(f, 'input[aria-label="Hasta"]', '2026-12-31');
    (el(f).querySelector('input[name="sel-10"]') as HTMLInputElement).click();
    (el(f).querySelector('input[name="sel-11"]') as HTMLInputElement).click();
    f.detectChanges();
    btn(f, 'generar').click();
    await tick(f); f.detectChanges();
    expect(llamadas[0]).toEqual({ m: 'generar', args: [{ nombre: 'Cierre de fin de a\u00f1o', tramos: [{ fechaDesde: '2026-12-24', fechaHasta: '2026-12-31' }], personaIds: [10, 11] }] });
    expect(el(f).querySelector('#estado-colectiva')?.textContent).toContain('Borrador');
  });

  it('Generar_sin_datos_no_llama_a_la_API', async () => {
    const f = montar('generar');
    await tick(f); f.detectChanges();
    btn(f, 'generar').click();
    await tick(f); f.detectChanges();
    expect(llamadas.length).toBe(0);
    expect(el(f).textContent).toContain('El nombre del proceso es obligatorio.');
    expect(el(f).textContent).toContain('Seleccione al menos un funcionario.');
  });

  it('Solicitar_muestra_el_aviso_de_excluidos', async () => {
    const f = montar('generar');
    await tick(f); f.detectChanges();
    (el(f).querySelector('button[name="ver"]') as HTMLButtonElement).click();
    await tick(f); f.detectChanges();
    // El detalle abierto esta Solicitado; usar Borrador para solicitar.
    (f.componentInstance as unknown as { detalle: { set(v: unknown): void } }).detalle.set(detalle('Borrador'));
    f.detectChanges();
    btn(f, 'solicitar').click();
    await tick(f); f.detectChanges();
    expect(llamadas.some(l => l.m === 'solicitar' && l.args[0] === 7)).toBe(true);
    expect(el(f).querySelector('#aviso-excluidos')?.textContent).toContain('no est\u00e1 activa');
  });

  it('Lista_los_procesos_con_su_estado', async () => {
    const f = montar('aprobar');
    await tick(f); f.detectChanges();
    expect(el(f).querySelector('#tabla-procesos')?.textContent).toContain('Solicitado');
    expect(el(f).querySelector('#tabla-candidatos')).toBeNull(); // sin formulario de generacion en modo aprobar
  });

  it('Aprobar_llama_al_endpoint_y_muestra_el_estado', async () => {
    const f = montar('aprobar');
    await tick(f); f.detectChanges();
    (el(f).querySelector('button[name="ver"]') as HTMLButtonElement).click();
    await tick(f); f.detectChanges();
    btn(f, 'aprobar').click();
    await tick(f); f.detectChanges();
    expect(llamadas).toEqual([{ m: 'aprobar', args: [7] }]);
    expect(el(f).querySelector('#estado-colectiva')?.textContent).toContain('Aprobado');
  });

  it('Aprobar_muestra_el_409_de_separacion_de_deberes', async () => {
    falla = new HttpErrorResponse({ status: 409, error: { error: 'Separaci\u00f3n de deberes: quien genera el proceso colectivo no puede aprobarlo.' } });
    const f = montar('aprobar');
    await tick(f); f.detectChanges();
    (el(f).querySelector('button[name="ver"]') as HTMLButtonElement).click();
    await tick(f); f.detectChanges();
    btn(f, 'aprobar').click();
    await tick(f); f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')?.textContent).toContain('Separaci\u00f3n de deberes');
  });

  it('Rechazar_envia_el_motivo', async () => {
    const f = montar('aprobar');
    await tick(f); f.detectChanges();
    (el(f).querySelector('button[name="ver"]') as HTMLButtonElement).click();
    await tick(f); f.detectChanges();
    btn(f, 'rechazar').click();
    await tick(f); f.detectChanges();
    const ta = el(f).querySelector('textarea') as HTMLTextAreaElement;
    ta.value = 'Fechas no autorizadas'; ta.dispatchEvent(new Event('input'));
    await tick(f); f.detectChanges();
    (el(f).querySelector('g360-motivo-form button[type="submit"]') as HTMLButtonElement).click();
    await tick(f); f.detectChanges();
    expect(llamadas).toEqual([{ m: 'rechazar', args: [7, 'Fechas no autorizadas'] }]);
    expect(el(f).querySelector('#estado-colectiva')?.textContent).toContain('Rechazado');
  });
});
