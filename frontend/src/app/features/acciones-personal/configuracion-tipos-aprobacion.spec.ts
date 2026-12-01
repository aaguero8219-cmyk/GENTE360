import { TestBed } from '@angular/core/testing';
import { ConfiguracionTiposAprobacionComponent } from './configuracion-tipos-aprobacion';
import { AccionesPersonalApi, TipoAprobacion } from '@core/api/acciones-personal.api';
import { PersonasApi } from '@core/api/personas.api';
import { SesionStore } from '@core/auth/sesion.store';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const tipo: TipoAprobacion = { id: 4, nombre: 'Cadena est\u00e1ndar', activo: true, pasos: [{ orden: 1, aprobadorPersonaId: 10 }] };

type C = {
  seleccionar(t: TipoAprobacion): void;
  agregarNivel(personaId: number): void;
  agregarAlNivel(idx: number, personaId: number): void;
  quitar(idx: number, personaId: number): void;
  subir(idx: number): void;
  bajar(idx: number): void;
  niveles(): number[][];
  guardarPasos(): Promise<void>;
};

describe('ConfiguracionTiposAprobacion', () => {
  const llamadas: { m: string; args: unknown[] }[] = [];
  const apiMock = {
    tiposAprobacion: async () => [tipo],
    crearTipoAprobacion: async (...args: unknown[]) => { llamadas.push({ m: 'crear', args }); return tipo; },
    actualizarTipoAprobacion: async (...args: unknown[]) => { llamadas.push({ m: 'actualizar', args }); return tipo; },
    guardarPasos: async (...args: unknown[]) => { llamadas.push({ m: 'pasos', args }); return tipo; },
  };
  const personasMock = {
    listar: async () => ({
      items: [{ id: 10, nombre: 'Ana', primerApellido: 'Mora' }, { id: 11, nombre: 'Luis', primerApellido: 'Rojas' }],
      total: 2, pagina: 1, tamano: 200,
    }),
  };

  beforeEach(() => {
    localStorage.clear();
    llamadas.length = 0;
    TestBed.configureTestingModule({ providers: [
      { provide: AccionesPersonalApi, useValue: apiMock }, { provide: PersonasApi, useValue: personasMock },
    ] });
  });
  afterEach(() => localStorage.clear());

  async function abrir(permisos: string[] = ['acciones-personal.configurar']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos }));
    const f = TestBed.createComponent(ConfiguracionTiposAprobacionComponent);
    await f.whenStable();
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  it('Lista_tipos_renderiza', async () => {
    const f = await abrir();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Cadena est\u00e1ndar');
  });

  it('Editor_agrega_niveles_varias_personas_por_orden_y_reordena', async () => {
    const f = await abrir();
    const c = f.componentInstance as unknown as C;
    c.seleccionar(tipo);
    expect(c.niveles()).toEqual([[10]]);
    c.agregarNivel(11);
    c.agregarAlNivel(0, 11);
    expect(c.niveles()).toEqual([[10, 11], [11]]);
    c.bajar(0);
    expect(c.niveles()).toEqual([[11], [10, 11]]);
    c.subir(1);
    expect(c.niveles()).toEqual([[10, 11], [11]]);
    c.quitar(0, 10);
    expect(c.niveles()).toEqual([[11], [11]]);
  });

  it('No_repite_la_misma_persona_en_un_nivel', async () => {
    const f = await abrir();
    const c = f.componentInstance as unknown as C;
    c.seleccionar(tipo);
    c.agregarAlNivel(0, 10);
    expect(c.niveles()).toEqual([[10]]);
  });

  it('Guardar_pasos_envia_orden_contiguo_con_varias_personas', async () => {
    const f = await abrir();
    const c = f.componentInstance as unknown as C;
    c.seleccionar(tipo);
    c.agregarAlNivel(0, 11);
    c.agregarNivel(10);
    await c.guardarPasos();
    expect(llamadas.map((x) => x.m)).toEqual(['pasos']);
    expect(llamadas[0].args[0]).toBe(4);
    expect(llamadas[0].args[1]).toEqual([
      { orden: 1, aprobadorPersonaId: 10 }, { orden: 1, aprobadorPersonaId: 11 }, { orden: 2, aprobadorPersonaId: 10 },
    ]);
  });

  it('Sin_permiso_no_guarda_ni_muestra_boton_nuevo', async () => {
    const f = await abrir([]);
    const c = f.componentInstance as unknown as C;
    c.seleccionar(tipo);
    c.agregarNivel(11);
    await c.guardarPasos();
    expect(llamadas).toEqual([]);
    const botones = [...(f.nativeElement as HTMLElement).querySelectorAll('button')].map((b) => b.textContent ?? '');
    expect(botones.some((t) => t.includes('Nuevo tipo'))).toBe(false);
  });
});
