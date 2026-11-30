import { TestBed } from '@angular/core/testing';
import { ConfiguracionIncapacidadesComponent } from './configuracion-incapacidades';
import { IncapacidadesApi, TipoIncapacidad } from '@core/api/incapacidades.api';
import { SesionStore } from '@core/auth/sesion.store';

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const tipo: TipoIncapacidad = {
  id: 7, nombre: 'Enfermedad CCSS', codigo: 'ENF', emisora: 'CCSS', porcentajeSubsidio: 60, diasComplemento: 3,
  cuentaAntiguedad: true, activo: true,
};

type C = {
  cambiar(k: string, v: unknown): void;
  cambiarNumero(k: string, v: unknown): void;
  guardar(): Promise<void>;
  error(): string;
};

describe('ConfiguracionIncapacidades', () => {
  const llamadas: { m: string; args: unknown[] }[] = [];
  const apiMock = {
    tipos: async () => [tipo],
    crearTipo: async (...args: unknown[]) => { llamadas.push({ m: 'crear', args }); return tipo; },
    actualizarTipo: async (...args: unknown[]) => { llamadas.push({ m: 'actualizar', args }); return tipo; },
  };

  beforeEach(() => {
    localStorage.clear();
    llamadas.length = 0;
    TestBed.configureTestingModule({ providers: [{ provide: IncapacidadesApi, useValue: apiMock }] });
  });
  afterEach(() => localStorage.clear());

  async function abrir(permisos: string[] = ['incapacidades.configurar']) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos }));
    const f = TestBed.createComponent(ConfiguracionIncapacidadesComponent);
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

  it('Lista_tipos_renderiza', async () => {
    const f = await abrir();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Enfermedad CCSS');
  });

  it('Guardar_nuevo_llama_crearTipo_con_emisora_string', async () => {
    const f = await abrir();
    await pulsar(f, boton(f.nativeElement, 'Nuevo tipo'));
    const c = f.componentInstance as unknown as C;
    c.cambiar('nombre', 'Riesgo de trabajo');
    c.cambiar('codigo', 'RT');
    c.cambiar('emisora', 'INS');
    c.cambiarNumero('porcentajeSubsidio', '100');
    await c.guardar();
    expect(llamadas.map((x) => x.m)).toEqual(['crear']);
    const a = llamadas[0].args[0] as { emisora: string; porcentajeSubsidio: number; codigo: string };
    expect(a.emisora).toBe('INS');
    expect(a.porcentajeSubsidio).toBe(100);
    expect(a.codigo).toBe('RT');
  });

  it('Emisora_por_defecto_CCSS', async () => {
    const f = await abrir();
    await pulsar(f, boton(f.nativeElement, 'Nuevo tipo'));
    const c = f.componentInstance as unknown as C;
    c.cambiar('nombre', 'X');
    c.cambiar('codigo', 'X');
    await c.guardar();
    expect((llamadas[0].args[0] as { emisora: string }).emisora).toBe('CCSS');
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
    await f.whenStable();
    expect(llamadas.map((x) => x.m)).toEqual(['actualizar']);
    expect(llamadas[0].args[0]).toBe(7);
    const a = llamadas[0].args[1] as { activo: boolean; emisora: string };
    expect(a.activo).toBe(false);
    expect(a.emisora).toBe('CCSS');
  });

  it('Porcentaje_fuera_de_0_100_no_guarda', async () => {
    const f = await abrir();
    await pulsar(f, boton(f.nativeElement, 'Nuevo tipo'));
    const c = f.componentInstance as unknown as C;
    c.cambiar('nombre', 'X');
    c.cambiar('codigo', 'X');
    c.cambiarNumero('porcentajeSubsidio', '101');
    await c.guardar();
    expect(llamadas.length).toBe(0);
    expect(c.error()).toContain('porcentaje');
    c.cambiarNumero('porcentajeSubsidio', '-1');
    await c.guardar();
    expect(llamadas.length).toBe(0);
  });

  it('Dias_negativos_no_guarda', async () => {
    const f = await abrir();
    await pulsar(f, boton(f.nativeElement, 'Nuevo tipo'));
    const c = f.componentInstance as unknown as C;
    c.cambiar('nombre', 'X');
    c.cambiar('codigo', 'X');
    c.cambiarNumero('diasComplemento', '-2');
    await c.guardar();
    expect(llamadas.length).toBe(0);
    expect(c.error()).toContain('complemento');
  });

  it('Sin_permiso_oculta_edicion', async () => {
    const f = await abrir([]);
    const txt = [...(f.nativeElement as HTMLElement).querySelectorAll('button')].map((b) => b.textContent).join('|');
    expect(txt).not.toContain('Nuevo tipo');
    expect(txt).not.toContain('Editar');
  });
});
