import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { MiEquipoComponent } from './mi-equipo';
import { EquipoApi } from '@core/api/equipo.api';

const ok = {
  resumen: async () => ({
    dotacion: { totalActivos: 12, totalPasivos: 1, totalPreingreso: 0, porEstado: [], porUnidad: [], porCondicion: [] },
    vacaciones: { totalDevengado: 90, totalReservado: 2, totalDisponible: 55, totalConsumido: 33, porUnidad: [] },
  }),
  roster: async () => ({
    items: [{ id: 7, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-1111-1111', nombre: 'Ana', primerApellido: 'Mora',
      segundoApellido: null, correo: null, unidadId: 1, estado: 'Activo', fechaIngreso: '2020-01-01' }],
    total: 1, pagina: 1, tamano: 20,
  }),
  vencimientos: async () => ({
    nombramientos: [{ personaId: 7, personaNombre: 'Ana Mora', puesto: 'Analista', unidadId: 1, vigenciaHasta: '2026-12-20' }],
    incapacidades: [{ personaId: 8, personaNombre: 'Luis Rojas', unidadId: 1, fechaFin: '2026-12-10', tipoNombre: 'Enfermedad' }],
  }),
  pendientes: async () => ({ items: [], total: 3, pagina: 1, tamano: 1 }),
  plazas: async () => [],
};

async function abrir(api: unknown) {
  TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: EquipoApi, useValue: api }] });
  const f = TestBed.createComponent(MiEquipoComponent);
  await f.whenStable();
  await new Promise((r) => setTimeout(r));
  await f.whenStable();
  f.detectChanges();
  return f.nativeElement as HTMLElement;
}

describe('MiEquipo', () => {
  it('muestra KPIs, roster con enlace al expediente y vencimientos', async () => {
    const el = await abrir(ok);
    const kpi = (k: string) => el.querySelector(`[data-kpi="${k}"] .kv`)?.textContent?.trim();
    expect(kpi('activos')).toBe('12');
    expect(kpi('vacaciones')).toBe('55');
    expect(kpi('pendientes')).toBe('3');
    expect(kpi('vencimientos')).toBe('2');
    const fila = el.querySelector('[data-tabla="roster"] tbody tr');
    expect(fila?.textContent).toContain('Ana Mora');
    expect(fila?.querySelector('a')?.getAttribute('href')).toBe('/personas/7');
    const venc = el.querySelector('[data-seccion="vencimientos"]')?.textContent ?? '';
    expect(venc).toContain('Analista');
    expect(venc).toContain('Luis Rojas');
  });

  it('pinta la seccion Plazas de mi equipo en solo lectura desde EquipoApi.plazas()', async () => {
    const el = await abrir({
      ...ok,
      plazas: async () => [{ unidadId: 1, unidad: 'Unidad Uno', plazas: 5, ocupadas: 3, vacantes: 1, congeladas: 1, montoAutorizado: 5000000, montoOcupado: 3000000 }],
    });
    const sec = el.querySelector('[data-seccion="plazas"]');
    expect(sec?.textContent).toContain('Plazas de mi equipo');
    expect(sec?.textContent).toContain('Unidad Uno');
    expect(sec?.querySelector('tbody tr')?.querySelectorAll('td')[1].textContent?.trim()).toBe('5');
    expect(sec?.querySelector('button, input, select, form')).toBeNull();
  });

  it('ante 403 de plazas tambien muestra sin equipo', async () => {
    const el = await abrir({ ...ok, plazas: async () => { throw new HttpErrorResponse({ status: 403 }); } });
    expect(el.querySelector('[data-aviso="sin-equipo"]')).not.toBeNull();
    expect(el.querySelector('[data-seccion="plazas"]')).toBeNull();
  });

  it('ante 403 muestra el aviso de sin equipo y no rompe', async () => {
    const el = await abrir({ ...ok, resumen: async () => { throw new HttpErrorResponse({ status: 403 }); } });
    expect(el.querySelector('[data-aviso="sin-equipo"]')).not.toBeNull();
    expect(el.querySelector('[data-kpi]')).toBeNull();
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });
});
