import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { PlazaDetalleComponent } from './plaza-detalle';
import { PlazasApi } from '@core/api/plazas.api';
import { ClasificacionApi } from '@core/api/clasificacion.api';
import { Autorizacion } from '@core/auth/autorizacion';

const detalle = {
  plaza: { id: 5, numero: 'P-001', clase: 'Profesional 2', jornada: 'Completa', unidadId: 1, condicion: 'Propiedad',
    categoriaSalarial: 'C5', montoBase: 900000, partida: '0.01.01', estado: 'Activa', fechaCreacion: '2024-01-01T00:00:00Z' },
  ocupante: { personaId: 7, personaNombre: 'Ana Mora', vigenciaDesde: '2024-01-01', vigenciaHasta: null },
  movimientos: [
    { id: 1, plazaId: 5, tipo: 'Creacion', fecha: '2024-01-01', justificacion: 'Plaza nueva por ley', unidadId: 1, clase: 'Profesional 2',
      jornada: 'Completa', condicion: 'Propiedad', categoriaSalarial: null, montoBase: 900000, partida: null, estado: 'Activa',
      registradoPor: 1, fechaCreacion: '2024-01-01T00:00:00Z' },
  ],
};

async function abrir(permisos: string[], api: Record<string, unknown> = {}) {
  TestBed.configureTestingModule({
    providers: [provideRouter([]),
      { provide: PlazasApi, useValue: { detalle: async () => detalle, ...api } },
      { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } },
      { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: '5' })).asObservable() } }],
  });
  const f = TestBed.createComponent(PlazaDetalleComponent);
  await f.whenStable();
  await new Promise((r) => setTimeout(r));
  await f.whenStable();
  f.detectChanges();
  return { f, el: f.nativeElement as HTMLElement };
}

describe('PlazaDetalle', () => {
  it('muestra datos, ocupante e historial de movimientos', async () => {
    const { el } = await abrir(['plazas.ver']);
    expect(el.textContent).toContain('P-001');
    expect(el.querySelector('[data-seccion="ocupante"]')?.textContent).toContain('Ana Mora');
    const hist = el.querySelector('[data-seccion="historial"]')?.textContent ?? '';
    expect(hist).toContain('Creaci\u00f3n');
    expect(hist).toContain('Plaza nueva por ley');
  });

  it('oculta los botones de movimiento sin plazas.gestionar', async () => {
    const { el } = await abrir(['plazas.ver']);
    expect(el.querySelector('[data-movimiento]')).toBeNull();
  });

  it('muestra los botones de movimiento con plazas.gestionar', async () => {
    const { el } = await abrir(['plazas.ver', 'plazas.gestionar']);
    for (const m of ['trasladar', 'reclasificar', 'presupuesto', 'congelar', 'eliminar'])
      expect(el.querySelector(`[data-movimiento="${m}"]`)).not.toBeNull();
    expect(el.querySelector('[data-movimiento="reactivar"]')).toBeNull();
  });

  it('congelar exige motivo y llama al API con la justificacion', async () => {
    const congelar = vi.fn(async () => undefined);
    const { f, el } = await abrir(['plazas.ver', 'plazas.gestionar'], { congelar });
    (el.querySelector('[data-movimiento="congelar"]') as HTMLButtonElement).click();
    f.detectChanges();
    await f.whenStable();
    const ta =el.querySelector('g360-motivo-form textarea') as HTMLTextAreaElement;
    ta.value = 'Recorte presupuestario';
    ta.dispatchEvent(new Event('input'));
    f.detectChanges();
    (el.querySelector('g360-motivo-form button[type="submit"]') as HTMLButtonElement).click();
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    expect(congelar).toHaveBeenCalledWith(5, { justificacion: 'Recorte presupuestario' });
  });

  it('muestra la clasificacion y la envia en un cambio de presupuesto', async () => {
    const clasif = { claseDePuestoId: 1, especialidadId: 2, categoriaSalarialId: 3, programa: '01' };
    const conClasif = { ...detalle, plaza: { ...detalle.plaza, ...clasif } };
    const presupuesto = vi.fn(async () => undefined);
    TestBed.configureTestingModule({
      providers: [provideRouter([]),
        { provide: PlazasApi, useValue: { detalle: async () => conClasif, presupuesto } },
        { provide: ClasificacionApi, useValue: {
          clases: async () => [{ id: 1, codigo: 'PROF2', nombre: 'Profesional 2', activo: true }],
          especialidades: async () => [{ id: 2, codigo: 'ADM', nombre: 'Administracion', claseDePuestoId: 1, activo: true }],
          categorias: async () => [{ id: 3, codigoCategoria: 'C-12', activo: true }],
        } },
        { provide: Autorizacion, useValue: { tienePermiso: () => true } },
        { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: '5' })).asObservable() } }],
    });
    const f = TestBed.createComponent(PlazaDetalleComponent);
    const el = f.nativeElement as HTMLElement;
    const esperar = async () => { await f.whenStable(); await new Promise((r) => setTimeout(r)); await f.whenStable(); f.detectChanges(); };
    await esperar();
    await esperar();
    const sec = el.querySelector('[data-seccion="clasificacion"]')?.textContent ?? '';
    expect(sec).toContain('PROF2 \u2014 Profesional 2');
    expect(sec).toContain('ADM \u2014 Administracion');
    expect(sec).toContain('C-12');

    (el.querySelector('[data-movimiento="presupuesto"]') as HTMLButtonElement).click();
    await esperar();
    await esperar();
    const ta = el.querySelector('#mv-justificacion') as HTMLTextAreaElement;
    ta.value = 'Ajuste';
    ta.dispatchEvent(new Event('input'));
    f.detectChanges();
    (el.querySelector('form button[type="submit"]') as HTMLButtonElement).click();
    await esperar();
    expect(presupuesto).toHaveBeenCalledTimes(1);
    expect((presupuesto.mock.calls[0] as unknown[])[1]).toMatchObject({ ...clasif, justificacion: 'Ajuste' });
  });
});
