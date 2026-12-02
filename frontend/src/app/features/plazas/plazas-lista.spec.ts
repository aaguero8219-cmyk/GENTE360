import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PlazasListaComponent } from './plazas-lista';
import { PlazasApi } from '@core/api/plazas.api';
import { Autorizacion } from '@core/auth/autorizacion';

const fila = (id: number, numero: string, estado: string, ocupante: unknown) => ({
  id, numero, clase: 'Profesional 2', jornada: 'Completa', unidadId: 1, condicion: 'Propiedad',
  categoriaSalarial: null, montoBase: 900000, partida: null, estado, ocupante,
});
const pagina = {
  total: 2,
  items: [
    fila(5, 'P-001', 'Activa', { personaId: 7, personaNombre: 'Ana Mora', vigenciaDesde: '2024-01-01', vigenciaHasta: null }),
    fila(6, 'P-002', 'Congelada', null),
  ],
};

async function abrir(permisos: string[] = ['plazas.ver', 'plazas.gestionar']) {
  TestBed.configureTestingModule({
    providers: [provideRouter([]), { provide: PlazasApi, useValue: { listar: async () => pagina } },
      { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } }],
  });
  const f = TestBed.createComponent(PlazasListaComponent);
  await f.whenStable();
  await new Promise((r) => setTimeout(r));
  await f.whenStable();
  f.detectChanges();
  return f.nativeElement as HTMLElement;
}

describe('PlazasLista', () => {
  it('pinta filas con badge de estado/ocupacion y enlace al detalle', async () => {
    const el = await abrir();
    const filas = el.querySelectorAll('[data-tabla="plazas"] tbody tr');
    expect(filas.length).toBe(2);
    expect(filas[0].textContent).toContain('P-001');
    expect(filas[0].querySelector('[data-badge="ocupacion"]')?.textContent).toContain('Ocupada');
    expect(filas[0].textContent).toContain('Ana Mora');
    expect(filas[0].querySelector('a[data-enlace="detalle"]')?.getAttribute('href')).toBe('/plazas/5');
    expect(filas[1].querySelector('[data-badge="estado"]')?.textContent).toContain('Congelada');
    expect(filas[1].querySelector('[data-badge="ocupacion"]')?.textContent).toContain('Vacante');
  });

  it('muestra "Nueva plaza" solo con plazas.gestionar', async () => {
    expect((await abrir()).querySelector('[data-enlace="nueva"]')).not.toBeNull();
    TestBed.resetTestingModule();
    expect((await abrir(['plazas.ver'])).querySelector('[data-enlace="nueva"]')).toBeNull();
  });
});
