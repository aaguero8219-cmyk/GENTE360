import { TestBed } from '@angular/core/testing';
import { ConfiguracionVacacionesComponent } from './configuracion-vacaciones';
import { VacacionesConfigApi } from '@core/api/vacaciones.api';
import { CatalogosApi } from '@core/api/catalogos.api';
import { PersonasApi } from '@core/api/personas.api';
import { SesionStore } from '@core/auth/sesion.store';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const programas = [{ id: 1, nombre: 'Programa general', activo: true, tramos: [{ desdeMeses: 0, diasHabilesPorAnio: 12 }] }];

describe('ConfiguracionVacaciones', () => {
  const llamadas: { m: string; args: unknown[] }[] = [];
  let unidadesFalla = false;

  const apiMock = {
    programas: async () => programas,
    crearPrograma: async (...args: unknown[]) => { llamadas.push({ m: 'crear', args }); return programas[0]; },
    actualizarPrograma: async (...args: unknown[]) => { llamadas.push({ m: 'actualizar', args }); return programas[0]; },
    desactivarPrograma: async () => undefined,
    feriados: async () => [],
    aprobadores: async () => [],
  };

  beforeEach(() => {
    localStorage.clear();
    llamadas.length = 0;
    unidadesFalla = false;
    TestBed.configureTestingModule({
      providers: [
        { provide: VacacionesConfigApi, useValue: apiMock },
        { provide: CatalogosApi, useValue: { unidades: async () => { if (unidadesFalla) throw new Error('x'); return []; } } },
        { provide: PersonasApi, useValue: { listar: async () => ({ items: [], total: 0, pagina: 1, tamano: 200 }) } },
      ],
    });
  });
  afterEach(() => localStorage.clear());

  async function abrir(permisos: string[] = ['vacaciones.configurar']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos }));
    const f = TestBed.createComponent(ConfiguracionVacacionesComponent);
    await f.whenStable();
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  const boton = (el: HTMLElement, texto: string) =>
    [...el.querySelectorAll('button')].find((b) => b.textContent?.includes(texto)) as HTMLButtonElement;
  const pulsar = async (f: { whenStable(): Promise<unknown>; detectChanges(): void }, b: HTMLElement) => {
    b.click();
    await f.whenStable();
    f.detectChanges();
  };

  it('Lista_programas_renderiza', async () => {
    const f = await abrir();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Programa general');
  });

  it('Agregar_y_quitar_tramo_actualiza_el_signal', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    await pulsar(f, boton(el, 'Nuevo programa'));
    const c = f.componentInstance as unknown as { form: () => { tramos: unknown[] } };
    expect(c.form().tramos.length).toBe(1);
    await pulsar(f, boton(el, 'Agregar tramo'));
    expect(c.form().tramos.length).toBe(2);
    await pulsar(f, boton(el, 'Quitar'));
    expect(c.form().tramos.length).toBe(1);
  });

  it('Guardar_nuevo_llama_crearPrograma', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    await pulsar(f, boton(el, 'Nuevo programa'));
    const c = f.componentInstance as unknown as { cambiar(k: string, v: unknown): void; guardar(): Promise<void> };
    c.cambiar('nombre', 'Nuevo');
    await c.guardar();
    expect(llamadas.map((x) => x.m)).toEqual(['crear']);
    expect((llamadas[0].args[0] as { nombre: string }).nombre).toBe('Nuevo');
  });

  it('Guardar_existente_llama_actualizarPrograma', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    await pulsar(f, boton(el, 'Editar'));
    const c = f.componentInstance as unknown as { guardar(): Promise<void> };
    await c.guardar();
    expect(llamadas.map((x) => x.m)).toEqual(['actualizar']);
    expect(llamadas[0].args[0]).toBe(1);
  });

  it('Guardar_deshabilitado_si_dependencias_no_cargaron', async () => {
    unidadesFalla = true;
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    await pulsar(f, boton(el, 'Nuevo programa'));
    expect(boton(el, 'Guardar').disabled).toBe(true);
    const c = f.componentInstance as unknown as { cambiar(k: string, v: unknown): void; guardar(): Promise<void> };
    c.cambiar('nombre', 'X');
    await c.guardar();
    expect(llamadas.length).toBe(0);
  });

  it('Sin_permiso_oculta_edicion', async () => {
    const f = await abrir([]);
    const txt = [...(f.nativeElement as HTMLElement).querySelectorAll('button')].map((b) => b.textContent).join('|');
    expect(txt).not.toContain('Nuevo programa');
    expect(txt).not.toContain('Editar');
  });
});
