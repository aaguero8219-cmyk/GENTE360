import { TestBed } from '@angular/core/testing';
import { ConfiguracionTiposAccionComponent } from './configuracion-tipos-accion';
import { AccionesPersonalApi, TipoAccion, TipoAprobacion } from '@core/api/acciones-personal.api';
import { SesionStore } from '@core/auth/sesion.store';
import { rutas } from '../../app.routes';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const aprob: TipoAprobacion = { id: 4, nombre: 'Cadena', activo: true, pasos: [] };
const tipo: TipoAccion = { id: 9, nombre: 'Traslado interno', codigo: 'TRA', clase: 'Traslado', tipoAprobacionId: 4, activo: true };

type C = {
  nuevo(): void;
  editar(t: TipoAccion): void;
  cambiar(k: string, v: unknown): void;
  guardar(): Promise<void>;
  desactivar(t: TipoAccion): Promise<void>;
  error(): string;
};

describe('ConfiguracionTiposAccion', () => {
  const llamadas: { m: string; args: unknown[] }[] = [];
  const apiMock = {
    tiposAccion: async () => [tipo],
    tiposAprobacion: async () => [aprob],
    crearTipoAccion: async (...args: unknown[]) => { llamadas.push({ m: 'crear', args }); return tipo; },
    actualizarTipoAccion: async (...args: unknown[]) => { llamadas.push({ m: 'actualizar', args }); return tipo; },
  };

  beforeEach(() => {
    localStorage.clear();
    llamadas.length = 0;
    TestBed.configureTestingModule({ providers: [{ provide: AccionesPersonalApi, useValue: apiMock }] });
  });
  afterEach(() => localStorage.clear());

  async function abrir(permisos: string[] = ['acciones-personal.configurar']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos }));
    const f = TestBed.createComponent(ConfiguracionTiposAccionComponent);
    await f.whenStable();
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  it('Lista_tipos_renderiza', async () => {
    const f = await abrir();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Traslado interno');
  });

  it('Crear_envia_clase_y_tipo_de_aprobacion', async () => {
    const f = await abrir();
    const c = f.componentInstance as unknown as C;
    c.nuevo();
    c.cambiar('nombre', 'Ascenso directo');
    c.cambiar('codigo', 'ASC');
    c.cambiar('clase', 'Ascenso');
    c.cambiar('tipoAprobacionId', 4);
    await c.guardar();
    expect(llamadas.map((x) => x.m)).toEqual(['crear']);
    expect(llamadas[0].args[0]).toEqual({ nombre: 'Ascenso directo', codigo: 'ASC', clase: 'Ascenso', tipoAprobacionId: 4, activo: true });
  });

  it('Crear_sin_tipo_de_aprobacion_no_llama_a_la_api', async () => {
    const f = await abrir();
    const c = f.componentInstance as unknown as C;
    c.nuevo();
    c.cambiar('nombre', 'X');
    c.cambiar('codigo', 'X');
    await c.guardar();
    expect(llamadas).toEqual([]);
    expect(c.error()).not.toBe('');
  });

  it('Editar_actualiza_y_desactivar_envia_activo_false', async () => {
    const f = await abrir();
    const c = f.componentInstance as unknown as C;
    c.editar(tipo);
    c.cambiar('nombre', 'Traslado');
    await c.guardar();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await c.desactivar(tipo);
    expect(llamadas.map((x) => x.m)).toEqual(['actualizar', 'actualizar']);
    expect(llamadas[0].args[0]).toBe(9);
    expect((llamadas[0].args[1] as { nombre: string }).nombre).toBe('Traslado');
    expect((llamadas[1].args[1] as { activo: boolean }).activo).toBe(false);
  });

  it('ofrece_las_dos_clases_de_escala', async () => {
    const f = await abrir();
    const c = f.componentInstance as unknown as C;
    c.nuevo();
    f.detectChanges();
    await f.whenStable();
    const opciones = [...(f.nativeElement as HTMLElement).querySelectorAll<HTMLOptionElement>('#tc-clase option')];
    const porValor = Object.fromEntries(opciones.map((o) => [o.value, o.textContent!.trim()]));
    expect(porValor['AumentoEscala']).toBe('Aumento por escala');
    expect(porValor['ActualizacionInformacion']).toBe('Actualizaci\u00f3n de informaci\u00f3n');
    c.cambiar('nombre', 'Aumento de escala');
    c.cambiar('codigo', 'AES');
    c.cambiar('clase', 'AumentoEscala');
    c.cambiar('tipoAprobacionId', 4);
    await c.guardar();
    expect((llamadas[0].args[0] as { clase: string }).clase).toBe('AumentoEscala');
  });

  it('Sin_permiso_no_abre_formulario_ni_guarda', async () => {
    const f = await abrir([]);
    const c = f.componentInstance as unknown as C;
    c.nuevo();
    await c.guardar();
    expect(llamadas).toEqual([]);
  });

  it('Rutas_de_configuracion_estan_protegidas_por_permiso', () => {
    const hijos = rutas.flatMap((r) => r.children ?? []);
    for (const p of ['acciones-personal/configuracion/aprobacion', 'acciones-personal/configuracion/tipos']) {
      const ruta = hijos.find((r) => r.path === p);
      expect(ruta, p).toBeDefined();
      expect(ruta!.canActivate?.length).toBe(1);
    }
  });
});
