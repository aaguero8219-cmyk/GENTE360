import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EstructuraSalarialLegalComponent } from './estructura-salarial-legal';
import { EstadoPlusPuesto, EstructuraSalarialClase, PlusMonto, PuestoSalarial } from './manual-puestos.service';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/manual-puestos`;

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const plus = (o: Partial<PlusMonto>): PlusMonto => ({
  plusId: 7, codigo: 'ANUALIDAD', nombre: 'Anualidad', tipo: 'Monetario', estado: 'Calculado', montoFijo: '812500.00', montoPorUnidad: null, ...o,
});
const puesto = (o: Partial<PuestoSalarial>): PuestoSalarial => ({
  plazaId: 1, puesto: 'P-1 Profesional', estadoBase: 'Disponible', esquema: 'Compuesto', base: '1250000.00', totalFijo: '2062500.00', pluses: [plus({})], ...o,
});
const clase = (puestos: PuestoSalarial[], veMontos = true): EstructuraSalarialClase => ({ veMontos, puestos });

describe('EstructuraSalarialLegal', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function esperar(f: { whenStable(): Promise<unknown> }) {
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
  }

  async function abrir(permisos: string[], datos: EstructuraSalarialClase | null, estado?: { status: number }) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos }));
    const f = TestBed.createComponent(EstructuraSalarialLegalComponent);
    f.componentRef.setInput('claseId', 7);
    await f.whenStable();
    const r = http.expectOne(`${base}/clases/7/estructura-salarial`);
    if (estado) r.flush({ codigo: 'x', mensaje: 'Fallo del servidor' }, { status: estado.status, statusText: 'Error' });
    else r.flush(datos);
    await esperar(f);
    return f;
  }

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const boton = (e: HTMLElement, texto: string) => [...e.querySelectorAll('button')].find((b) => (b.textContent ?? '').includes(texto));
  async function expandir(f: { whenStable(): Promise<unknown>; nativeElement: unknown }) {
    el(f).querySelector<HTMLButtonElement>('button[aria-expanded]')!.click();
    await esperar(f);
  }

  it('lista_los_puestos_y_al_expandir_muestra_base_pluses_y_total', async () => {
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([puesto({})]));
    expect(el(f).textContent).toContain('P-1 Profesional');
    const b = el(f).querySelector('button[aria-expanded]')!;
    expect(b.getAttribute('aria-expanded')).toBe('false');
    expect(el(f).textContent).not.toContain('812500.00');
    await expandir(f);
    expect(el(f).querySelector('button[aria-expanded]')!.getAttribute('aria-expanded')).toBe('true');
    const t = el(f).textContent!;
    expect(t).toContain('1250000.00');
    expect(t).toContain('812500.00');
    expect(t).toContain('2062500.00');
  });

  it('muestra_el_texto_de_cada_estado', async () => {
    const estados: [EstadoPlusPuesto, string][] = [
      ['Calculado', '555.00'], ['SinValores', 'Sin valores'], ['SinEscala', 'Sin escala aprobada'],
      ['SegunPersona', 'Seg\u00fan la persona'], ['SegunCarrera', 'Seg\u00fan carrera profesional'],
      ['NoAplicaSalarioGlobal', 'No aplica (salario global)'], ['SoloInformativo', 'Solo informativo'],
    ];
    const pluses = estados.map(([estado], i) => plus({ plusId: i + 1, codigo: `P${i}`, estado, montoFijo: estado === 'Calculado' ? '555.00' : null, montoPorUnidad: estado === 'SegunPersona' ? '1200.00' : null }));
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([puesto({ pluses })]));
    await expandir(f);
    const t = el(f).textContent!;
    for (const [, texto] of estados) expect(t).toContain(texto);
    expect(t).toContain('1200.00');
  });

  it('muestra_el_texto_de_la_base_sin_categoria_y_sin_escala', async () => {
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([
      puesto({ plazaId: 1, puesto: 'A', estadoBase: 'SinCategoria', base: null, totalFijo: null, pluses: [] }),
      puesto({ plazaId: 2, puesto: 'B', estadoBase: 'SinEscala', base: null, totalFijo: null, pluses: [] }),
    ]));
    for (const b of el(f).querySelectorAll<HTMLButtonElement>('button[aria-expanded]')) b.click();
    await esperar(f);
    expect(el(f).textContent).toContain('Puesto sin categor\u00eda salarial');
    expect(el(f).textContent).toContain('Sin escala aprobada');
  });

  it('sin_veMontos_muestra_codigo_nombre_y_el_aviso', async () => {
    const sinMontos = puesto({ estadoBase: null, esquema: null, base: null, totalFijo: null, pluses: [plus({ tipo: null, estado: null, montoFijo: null })] });
    const f = await abrir(['manual-puestos.ver', 'planilla.configurar'], clase([sinMontos], false));
    await expandir(f);
    const t = el(f).textContent!;
    expect(t).toContain('ANUALIDAD');
    expect(t).toContain('Anualidad');
    expect(t).toContain('Los montos requieren acceso a planillas');
    expect(boton(el(f), 'Valores')).toBeUndefined();
  });

  it('el_boton_valores_exige_planilla_configurar', async () => {
    const datos = clase([puesto({ pluses: [plus({}), plus({ plusId: 8, codigo: 'CARRERA', nombre: 'Carrera', estado: 'SegunCarrera', montoFijo: null })] })]);
    const f1 = await abrir(['manual-puestos.ver', 'planilla.ver'], datos);
    await expandir(f1);
    expect(boton(el(f1), 'Valores')).toBeUndefined();
    f1.destroy();

    const f2 = await abrir(['manual-puestos.ver', 'planilla.ver', 'planilla.configurar'], datos);
    await expandir(f2);
    const botones = [...el(f2).querySelectorAll('button')].filter((b) => (b.textContent ?? '').includes('Valores'));
    expect(botones.length).toBe(1);
    expect(botones[0].getAttribute('aria-label')).toContain('Anualidad');
  });

  it('clase_sin_plazas_muestra_estado_vacio', async () => {
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([]));
    expect(el(f).textContent).toContain('Esta clase no tiene plazas asignadas.');
  });

  it('error_de_carga_se_muestra', async () => {
    const f = await abrir(['manual-puestos.ver'], null, { status: 500 });
    expect(el(f).querySelector('[role="alert"]')!.textContent).toContain('Fallo del servidor');
  });
});
