import { TestBed } from '@angular/core/testing';
import { ConfiguracionPermisosComponent } from './configuracion-permisos';
import { PermisosApi, TipoPermiso } from '@core/api/permisos.api';
import { SesionStore } from '@core/auth/sesion.store';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const tipo: TipoPermiso = {
  id: 7, nombre: 'Licencia sin goce', codigo: 'LSG', conGoce: false, unidadMedida: 'Dias', afectaAntiguedad: true,
  topeAnual: 30, requiereJustificacion: true, activo: true,
};

type C = {
  form: () => { afectaAntiguedad: boolean } | null;
  cambiar(k: string, v: unknown): void;
  guardar(): Promise<void>;
  afectaHabilitado(): boolean;
};

describe('ConfiguracionPermisos', () => {
  const llamadas: { m: string; args: unknown[] }[] = [];
  const apiMock = {
    tipos: async () => [tipo],
    crearTipo: async (...args: unknown[]) => { llamadas.push({ m: 'crear', args }); return tipo; },
    actualizarTipo: async (...args: unknown[]) => { llamadas.push({ m: 'actualizar', args }); return tipo; },
  };

  beforeEach(() => {
    localStorage.clear();
    llamadas.length = 0;
    TestBed.configureTestingModule({ providers: [{ provide: PermisosApi, useValue: apiMock }] });
  });
  afterEach(() => localStorage.clear());

  async function abrir(permisos: string[] = ['permisos.configurar']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos }));
    const f = TestBed.createComponent(ConfiguracionPermisosComponent);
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
  const refrescar = async (f: { whenStable(): Promise<unknown>; detectChanges(): void }) => {
    await f.whenStable();
    f.detectChanges();
  };

  it('Lista_tipos_renderiza', async () => {
    const f = await abrir();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Licencia sin goce');
  });

  it('AfectaAntiguedad_solo_habilitado_con_Dias_y_sin_goce', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    await pulsar(f, boton(el, 'Nuevo tipo'));
    const c = f.componentInstance as unknown as C;
    const chk = () => el.querySelector('input[name="tp-antig"]') as HTMLInputElement;
    c.cambiar('unidadMedida', 'Dias');
    c.cambiar('conGoce', false);
    await refrescar(f);
    expect(c.afectaHabilitado()).toBe(true);
    expect(chk().disabled).toBe(false);
    c.cambiar('conGoce', true);
    await refrescar(f);
    expect(chk().disabled).toBe(true);
    c.cambiar('conGoce', false);
    c.cambiar('unidadMedida', 'Horas');
    await refrescar(f);
    expect(chk().disabled).toBe(true);
  });

  it('Al_deshabilitarse_AfectaAntiguedad_se_reinicia_a_false', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    await pulsar(f, boton(el, 'Nuevo tipo'));
    const c = f.componentInstance as unknown as C;
    c.cambiar('unidadMedida', 'Dias');
    c.cambiar('conGoce', false);
    c.cambiar('afectaAntiguedad', true);
    expect(c.form()!.afectaAntiguedad).toBe(true);
    c.cambiar('conGoce', true);
    expect(c.form()!.afectaAntiguedad).toBe(false);
    c.cambiar('conGoce', false);
    c.cambiar('afectaAntiguedad', true);
    c.cambiar('unidadMedida', 'Horas');
    expect(c.form()!.afectaAntiguedad).toBe(false);
  });

  it('Guardar_nuevo_llama_crearTipo', async () => {
    const f = await abrir();
    await pulsar(f, boton(f.nativeElement, 'Nuevo tipo'));
    const c = f.componentInstance as unknown as C;
    c.cambiar('nombre', 'Cita medica');
    c.cambiar('codigo', 'CM');
    await c.guardar();
    expect(llamadas.map((x) => x.m)).toEqual(['crear']);
    expect((llamadas[0].args[0] as { codigo: string }).codigo).toBe('CM');
  });

  it('Guardar_existente_llama_actualizarTipo', async () => {
    const f = await abrir();
    await pulsar(f, boton(f.nativeElement, 'Editar'));
    await (f.componentInstance as unknown as C).guardar();
    expect(llamadas.map((x) => x.m)).toEqual(['actualizar']);
    expect(llamadas[0].args[0]).toBe(7);
  });

  it('Desactivar_llama_actualizarTipo_con_activo_false', async () => {
    const f = await abrir();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await pulsar(f, boton(f.nativeElement, 'Desactivar'));
    await refrescar(f);
    expect(llamadas.map((x) => x.m)).toEqual(['actualizar']);
    expect(llamadas[0].args[0]).toBe(7);
    expect((llamadas[0].args[1] as { activo: boolean }).activo).toBe(false);
  });

  it('Sin_permiso_oculta_edicion', async () => {
    const f = await abrir([]);
    const txt = [...(f.nativeElement as HTMLElement).querySelectorAll('button')].map((b) => b.textContent).join('|');
    expect(txt).not.toContain('Nuevo tipo');
    expect(txt).not.toContain('Editar');
  });
});
