import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EstructuraSalarialLegalComponent } from './estructura-salarial-legal';
import { ColumnaValor, EstadoPlusPuesto, EstructuraSalarialClase, EstructuraSalarialPuesto, PlusMonto, PuestoSalarial, ValorPuesto } from './manual-puestos.service';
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
  const NBSP = '\u00a0';
  const detalleVacio = (plazaId: number): EstructuraSalarialPuesto => ({
    veMontos: true, puesto: puesto({ plazaId }), pluses: [],
  });
  const val = (o: Partial<ValorPuesto>): ValorPuesto => ({
    id: 1, columnaId: 5, columna: 'Col', columnaRetirada: false, modo: null, numero: null, texto: null, vigenteDesde: '2026-01-01', vigenteHasta: null,
    registradoPor: 1, registradoEn: '2026-01-01T00:00:00Z', cerradoPor: null, cerradoEn: null, ...o,
  });
  const col = (o: Partial<ColumnaValor>): ColumnaValor => ({ columnaId: 5, nombre: 'Col', tipoDato: 'Monetario', orden: 1, vigente: null, ...o });
  const detallePlus = (plazaId: number, plusId: number, columnas: ColumnaValor[]): EstructuraSalarialPuesto => ({
    ...detalleVacio(plazaId),
    pluses: [{ ...plus({ plusId }), asignadoDesde: null, columnas, historial: [] }],
  });

  /** Expande todos los puestos y responde las peticiones de detalle (por defecto, sin valores). */
  async function expandir(f: { whenStable(): Promise<unknown>; nativeElement: unknown }, det: (plazaId: number) => EstructuraSalarialPuesto = detalleVacio) {
    for (const b of el(f).querySelectorAll<HTMLButtonElement>('button[aria-expanded="false"]')) b.click();
    for (const r of http.match((x) => x.url.startsWith(`${base}/puestos/`))) {
      const id = Number(/puestos\/(\d+)\//.exec(r.request.url)![1]);
      r.flush(det(id));
    }
    await esperar(f);
  }

  it('lista_los_puestos_y_al_expandir_muestra_base_pluses_y_total', async () => {
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([puesto({})]));
    expect(el(f).textContent).toContain('P-1 Profesional');
    const b = el(f).querySelector('button[aria-expanded]')!;
    expect(b.getAttribute('aria-expanded')).toBe('false');
    expect(el(f).textContent).not.toContain('812');
    await expandir(f);
    expect(el(f).querySelector('button[aria-expanded]')!.getAttribute('aria-expanded')).toBe('true');
    const t = el(f).textContent!;
    expect(t).toContain(`\u20a1${NBSP}1${NBSP}250${NBSP}000,00`);
    expect(t).toContain(`\u20a1${NBSP}812${NBSP}500,00`);
    expect(t).toContain(`\u20a1${NBSP}2${NBSP}062${NBSP}500,00`);
    expect(t).not.toContain('1250000.00');
  });

  it('muestra_el_texto_de_cada_estado', async () => {
    const estados: [EstadoPlusPuesto, string][] = [
      ['Calculado', `\u20a1${NBSP}555,00`], ['SinValores', 'Sin valores'], ['SinEscala', 'Sin monto en la escala aprobada'],
      ['SegunPersona', 'Seg\u00fan la persona'], ['SegunCarrera', 'Seg\u00fan carrera profesional'],
      ['NoAplicaSalarioGlobal', 'No aplica (salario global)'], ['SoloInformativo', 'Solo informativo'],
    ];
    const pluses = estados.map(([estado], i) => plus({ plusId: i + 1, codigo: `P${i}`, estado, montoFijo: estado === 'Calculado' ? '555.00' : null, montoPorUnidad: estado === 'SegunPersona' ? '1200.00' : null }));
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([puesto({ pluses })]));
    await expandir(f);
    const t = el(f).textContent!;
    for (const [, texto] of estados) expect(t).toContain(texto);
    expect(t).toContain(`\u20a1${NBSP}1${NBSP}200,00 por unidad`);
  });

  it('muestra_el_texto_de_la_base_sin_categoria_y_sin_escala', async () => {
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([
      puesto({ plazaId: 1, puesto: 'A', estadoBase: 'SinCategoria', base: null, totalFijo: null, pluses: [] }),
      puesto({ plazaId: 2, puesto: 'B', estadoBase: 'SinEscala', base: null, totalFijo: null, pluses: [] }),
    ]));
    await expandir(f);
    expect(el(f).textContent).toContain('Puesto sin categor\u00eda salarial');
    expect(el(f).textContent).toContain('Sin monto en la escala aprobada');
  });

  it('esquema_global_rotula_salario_global_y_el_chip_sale_sin_monto_en_escala', async () => {
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([
      puesto({ plazaId: 1, puesto: 'A', esquema: 'Global', base: '900000.00', totalFijo: '900000.00', pluses: [] }),
      puesto({ plazaId: 2, puesto: 'B', estadoBase: 'SinEscala', esquema: 'Compuesto', base: null, totalFijo: null, pluses: [] }),
    ]));
    await expandir(f);
    const a = el(f).querySelector('#sal-1')!.textContent!;
    expect(a).toContain(`Salario global: \u20a1${NBSP}900${NBSP}000,00`);
    expect(a).not.toContain('Salario base');
    const b = el(f).querySelector('#sal-2')!.textContent!;
    expect(b).toContain('Sin monto en la escala aprobada');
    expect(b).toContain('Salario compuesto');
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

  it('al_expandir_pide_el_detalle_y_muestra_el_valor_en_el_puesto', async () => {
    const pluses = [plus({ plusId: 7, codigo: 'A', nombre: 'Aa' }), plus({ plusId: 8, codigo: 'B', nombre: 'Bb' }), plus({ plusId: 9, codigo: 'C', nombre: 'Cc' }), plus({ plusId: 10, codigo: 'D', nombre: 'Dd', estado: 'SegunCarrera', montoFijo: null })];
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([puesto({ pluses })]));
    expect(http.match((x) => x.url.startsWith(`${base}/puestos/`)).length).toBe(0);
    await expandir(f, (id) => ({
      ...detalleVacio(id),
      pluses: [
        { ...plus({ plusId: 7 }), asignadoDesde: null, historial: [], columnas: [col({ tipoDato: 'MontoOPorcentaje', vigente: val({ modo: 'Porcentaje', numero: '65.0000' }) })] },
        { ...plus({ plusId: 8 }), asignadoDesde: null, historial: [], columnas: [col({ tipoDato: 'CantidadDeMontoOPorcentaje', vigente: val({ modo: 'Monto', numero: '18000.0000' }) })] },
        { ...plus({ plusId: 9 }), asignadoDesde: null, historial: [], columnas: [
          col({ columnaId: 1, nombre: 'Tope', tipoDato: 'Monetario', vigente: val({ numero: '500.0000' }) }),
          col({ columnaId: 2, nombre: 'Nota', orden: 2, tipoDato: 'Texto', vigente: val({ texto: 'abc' }) }),
          col({ columnaId: 3, nombre: 'Vacia', orden: 3, tipoDato: 'Texto', vigente: null })] },
      ],
    }));
    const filas = [...el(f).querySelectorAll('tbody tr')].map((r) => r.textContent!);
    expect(el(f).textContent).toContain('Valor en este puesto');
    expect(filas[0]).toContain('65 % del salario base');
    expect(filas[1]).toContain(`\u20a1${NBSP}18${NBSP}000,00 por unidad`);
    expect(filas[2]).toContain(`Tope: \u20a1${NBSP}500,00; Nota: abc`);
    expect(filas[3]).toContain('\u2014');
  });

  it('sin_veMontos_no_pide_el_detalle_ni_muestra_la_columna', async () => {
    const sinMontos = puesto({ estadoBase: null, esquema: null, base: null, totalFijo: null, pluses: [plus({ tipo: null, estado: null, montoFijo: null })] });
    const f = await abrir(['manual-puestos.ver'], clase([sinMontos], false));
    el(f).querySelector<HTMLButtonElement>('button[aria-expanded]')!.click();
    await esperar(f);
    http.expectNone((x) => x.url.startsWith(`${base}/puestos/`));
    expect(el(f).textContent).not.toContain('Valor en este puesto');
  });

  it('si_el_detalle_falla_la_fila_sigue_mostrando_monto_y_estado', async () => {
    const f = await abrir(['manual-puestos.ver', 'planilla.ver'], clase([puesto({})]));
    el(f).querySelector<HTMLButtonElement>('button[aria-expanded]')!.click();
    http.expectOne(`${base}/puestos/1/estructura-salarial`).flush({ codigo: 'x', mensaje: 'boom' }, { status: 500, statusText: 'Error' });
    await esperar(f);
    const t = el(f).textContent!;
    expect(t).toContain(`\u20a1${NBSP}812${NBSP}500,00`);
    expect(t).toContain('Calculado');
    expect(t).toContain('P-1 Profesional');
    expect(t).toContain('\u2014');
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
