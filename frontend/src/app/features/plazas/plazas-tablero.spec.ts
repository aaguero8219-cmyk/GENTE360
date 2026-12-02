import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PlazasTableroComponent } from './plazas-tablero';
import { PlazasApi } from '@core/api/plazas.api';

const filas = [
  { unidadId: 1, unidad: 'Direcci\u00f3n', plazas: 10, ocupadas: 7, vacantes: 2, congeladas: 1, montoAutorizado: 5000000, montoOcupado: 3500000 },
  { unidadId: 2, unidad: 'Finanzas', plazas: 5, ocupadas: 4, vacantes: 1, congeladas: 0, montoAutorizado: 2000000, montoOcupado: 1600000 },
];

async function abrir(api: unknown) {
  TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: PlazasApi, useValue: api }] });
  const f = TestBed.createComponent(PlazasTableroComponent);
  await f.whenStable();
  await new Promise((r) => setTimeout(r));
  await f.whenStable();
  f.detectChanges();
  return { el: f.nativeElement as HTMLElement };
}

describe('PlazasTablero', () => {
  it('pinta los KPIs de dotacion y la tabla por unidad', async () => {
    const { el } = await abrir({ dotacion: async () => filas, descargarDotacionCsv: async () => undefined });
    const kpi = (k: string) => el.querySelector(`[data-kpi="${k}"] .kv`)?.textContent?.trim();
    expect(kpi('plazas')).toBe('15');
    expect(kpi('ocupadas')).toBe('11');
    expect(kpi('vacantes')).toBe('3');
    expect(kpi('congeladas')).toBe('1');
    expect(el.querySelectorAll('[data-tabla="dotacion"] tbody tr').length).toBe(2);
    expect(el.querySelector('[data-tabla="dotacion"]')?.textContent).toContain('Finanzas');
  });

  it('descarga el CSV de dotacion', async () => {
    const csv = vi.fn(async () => undefined);
    const { el } = await abrir({ dotacion: async () => filas, descargarDotacionCsv: csv });
    (el.querySelector('[data-accion="csv"]') as HTMLButtonElement).click();
    expect(csv).toHaveBeenCalled();
  });
});
