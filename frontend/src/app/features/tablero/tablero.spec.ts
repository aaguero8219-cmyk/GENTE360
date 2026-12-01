import { TestBed } from '@angular/core/testing';
import { HttpClient } from '@angular/common/http';
import { of } from 'rxjs';
import { TableroComponent } from './tablero';
import { ReportesApi } from '@core/api/reportes.api';
import { ApiService } from '@core/api/api';

const datos = {
  dotacion: async () => ({
    totalActivos: 42, totalPasivos: 5, totalPreingreso: 2,
    porEstado: [{ etiqueta: 'Activo', cantidad: 42 }],
    porUnidad: [{ unidadId: 1, unidad: 'Unidad Alfa', cantidad: 30 }, { unidadId: null, unidad: 'Sin unidad', cantidad: 12 }],
    porCondicion: [{ etiqueta: 'Propiedad', cantidad: 40 }],
  }),
  vacaciones: async () => ({
    totalDevengado: 100, totalReservado: 3, totalDisponible: 60, totalConsumido: 37,
    porUnidad: [{ unidadId: 1, unidad: 'Unidad Beta', devengado: 100, reservado: 3, disponible: 60, consumido: 37 }],
  }),
  permisos: async () => ({
    porTipo: [{ tipoId: 1, tipo: 'Cita medica', unidadMedida: 'Horas', cantidad: 8, solicitudes: 4 }, { tipoId: 2, tipo: 'Lactancia', unidadMedida: 'Horas', cantidad: 2, solicitudes: 3 }],
    porEstado: [{ etiqueta: 'Aprobada', cantidad: 7 }],
  }),
  incapacidades: async () => ({
    porTipo: [{ tipoId: 1, tipo: 'Enfermedad', emisora: 'CCSS', cantidad: 5, dias: 20 }],
  }),
  atestados: async () => ({ porEstado: [{ etiqueta: 'Pendiente', cantidad: 9 }], totalPendientes: 9 }),
};

describe('Tablero', () => {
  const descargas: string[] = [];
  const apiMock = {
    ...datos,
    descargarDotacion: async () => { descargas.push('dotacion'); },
    descargarVacaciones: async () => { descargas.push('vacaciones'); },
    descargarPermisos: async () => { descargas.push('permisos'); },
    descargarIncapacidades: async () => { descargas.push('incapacidades'); },
    descargarAtestados: async () => { descargas.push('atestados'); },
  };

  beforeEach(() => {
    descargas.length = 0;
    TestBed.configureTestingModule({ providers: [{ provide: ReportesApi, useValue: apiMock }] });
  });

  async function abrir() {
    const f = TestBed.createComponent(TableroComponent);
    await f.whenStable();
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  it('muestra los KPI de cabecera y las filas de las cinco tablas', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const kpi = (k: string) => el.querySelector(`[data-kpi="${k}"] .kv`)?.textContent?.trim();
    expect(kpi('activos')).toBe('42');
    expect(kpi('vacaciones-consumido')).toBe('37');
    expect(kpi('permisos')).toBe('7');
    expect(kpi('incapacidades')).toBe('5');
    expect(kpi('atestados')).toBe('9');
    expect(el.querySelectorAll('table').length).toBe(5);
    expect(el.textContent).toContain('Unidad Alfa');
    expect(el.textContent).toContain('Unidad Beta');
    expect(el.textContent).toContain('Lactancia');
    expect(el.textContent).toContain('CCSS');
    expect(el.textContent).toContain('Pendiente');
  });

  it('cada boton Exportar CSV llama a su descarga', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const botones = [...el.querySelectorAll('button')].filter((b) => b.textContent?.includes('Exportar CSV'));
    expect(botones.length).toBe(5);
    for (const b of botones) { b.click(); await f.whenStable(); }
    expect(descargas).toEqual(['dotacion', 'vacaciones', 'permisos', 'incapacidades', 'atestados']);
  });
});

describe('ApiService.descargar', () => {
  const urlOriginal = { crear: URL.createObjectURL, revocar: URL.revokeObjectURL };

  afterEach(() => {
    vi.restoreAllMocks();
    (URL as unknown as { createObjectURL: unknown }).createObjectURL = urlOriginal.crear;
    (URL as unknown as { revokeObjectURL: unknown }).revokeObjectURL = urlOriginal.revocar;
  });

  it('pide un blob, dispara la descarga con el nombre y libera la URL', async () => {
    const blob = new Blob(['a,b']);
    const get = vi.fn().mockReturnValue(of(blob));
    TestBed.configureTestingModule({ providers: [{ provide: HttpClient, useValue: { get } }] });
    const crear = vi.fn().mockReturnValue('blob:x');
    const revocar = vi.fn();
    (URL as unknown as { createObjectURL: unknown }).createObjectURL = crear;
    (URL as unknown as { revokeObjectURL: unknown }).revokeObjectURL = revocar;
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    let nombre = '';
    const orig = document.createElement.bind(document);
    vi.spyOn(document, 'createElement').mockImplementation((t: string) => {
      const e = orig(t);
      if (t === 'a') Object.defineProperty(e, 'download', { set: (v: string) => { nombre = v; }, get: () => nombre });
      return e;
    });

    await TestBed.inject(ApiService).descargar('/reportes/dotacion.csv', 'reportes-dotacion.csv');

    expect(get.mock.calls[0][0]).toContain('/reportes/dotacion.csv');
    expect(get.mock.calls[0][1]).toEqual({ responseType: 'blob' });
    expect(crear).toHaveBeenCalledWith(blob);
    expect(nombre).toBe('reportes-dotacion.csv');
    expect(click).toHaveBeenCalledTimes(1);
    expect(revocar).toHaveBeenCalledWith('blob:x');
  });
});
