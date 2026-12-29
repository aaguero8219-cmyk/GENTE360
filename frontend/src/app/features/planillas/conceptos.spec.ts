import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ConceptosComponent } from './conceptos';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/conceptos`;

const v1 = {
  id: 10, version: 1, cotiza: true, gravaRenta: true, sumaAguinaldo: true, sumaSalarioEscolar: true, permiteSalarioGlobal: false,
  tipoCalculo: 'MontoMensual', parametroCodigo: null, orden: 1, norma: 'Ley 2', vigenteDesde: '2026-01-01', vigenteHasta: null,
  estado: 'Aprobado', propuestoPor: 8, propuestoEn: '2026-01-01T00:00:00Z', resueltoPor: 7, resueltoEn: '2026-01-02T00:00:00Z',
};
const v2ajena = { ...v1, id: 11, version: 2, cotiza: false, orden: 2, estado: 'Propuesto', propuestoPor: 8, resueltoPor: null, resueltoEn: null };
const v2propia = { ...v2ajena, propuestoPor: 7 };
const salario = (v2: unknown) => ({ id: 1, codigo: 'SALARIO_BASE', nombre: 'Salario base', naturaleza: 'Pago', origen: 'General', versiones: [v1, v2], vigente: v1 });

const todo = ['planilla.ver', 'planilla.configurar', 'planilla.revisar'];
const EFECTOS = ['cotiza', 'gravaRenta', 'sumaAguinaldo', 'sumaSalarioEscolar', 'permiteSalarioGlobal'];

describe('Conceptos de planilla', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(lista: unknown[], permisos = todo) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(ConceptosComponent);
    await f.whenStable();
    http.expectOne(url).flush(lista);
    await esperar(f);
    return f;
  }

  async function llenarConcepto(f: { whenStable(): Promise<unknown> }, el: HTMLElement) {
    pulsar(el, 'Nuevo concepto');
    await esperar(f);
    llenar(el, 'co-codigo', 'SALARIO_BASE');
    llenar(el, 'co-nombre', 'Salario base');
    llenar(el, 'co-naturaleza', 'Pago');
    llenar(el, 'co-tipo', 'MontoMensual');
    llenar(el, 'co-orden', '1');
    llenar(el, 'co-norma', 'Ley de Salarios');
    llenar(el, 'co-desde', '2026-01-01');
  }

  it('un_formulario_sin_efecto_elegido_no_se_envia', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    await llenarConcepto(f, el);
    // Elige todos los efectos menos uno.
    for (const e of EFECTOS.slice(0, 4)) el.querySelector<HTMLInputElement>(`#co-${e}-si`)!.click();
    pulsar(el, 'Proponer concepto');
    http.expectNone(url);
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('efecto');
    const radio = el.querySelector<HTMLInputElement>('#co-permiteSalarioGlobal-si')!;
    const grupo = radio.closest('fieldset')!;
    expect(grupo.getAttribute('aria-describedby')).toBeTruthy();
  });

  it('los_efectos_no_tienen_valor_por_defecto', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Nuevo concepto');
    await esperar(f);
    for (const e of EFECTOS) {
      expect(el.querySelector<HTMLInputElement>(`#co-${e}-si`)!.checked).toBe(false);
      expect(el.querySelector<HTMLInputElement>(`#co-${e}-no`)!.checked).toBe(false);
    }
  });

  it('con_todos_los_efectos_elegidos_envia_booleanos_explicitos', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    await llenarConcepto(f, el);
    for (const e of EFECTOS) el.querySelector<HTMLInputElement>(`#co-${e}-${e === 'permiteSalarioGlobal' ? 'no' : 'si'}`)!.click();
    pulsar(el, 'Proponer concepto');
    const r = http.expectOne(url);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({
      codigo: 'SALARIO_BASE', nombre: 'Salario base', naturaleza: 'Pago', origen: 'General',
      cotiza: true, gravaRenta: true, sumaAguinaldo: true, sumaSalarioEscolar: true, permiteSalarioGlobal: false,
      tipoCalculo: 'MontoMensual', parametroCodigo: null, orden: 1, norma: 'Ley de Salarios', vigenteDesde: '2026-01-01', vigenteHasta: null,
    });
    r.flush(salario(v2ajena));
    await esperar(f);
    http.expectOne(url).flush([]);
    await esperar(f);
  });

  it('una_respuesta_409_muestra_el_motivo_y_conserva_lo_escrito', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    await llenarConcepto(f, el);
    for (const e of EFECTOS) el.querySelector<HTMLInputElement>(`#co-${e}-si`)!.click();
    pulsar(el, 'Proponer concepto');
    http.expectOne(url).flush({ mensaje: 'Ya existe un concepto con ese c\u00f3digo en la instituci\u00f3n.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Ya existe un concepto');
    expect(el.querySelector<HTMLInputElement>('#co-codigo')!.value).toBe('SALARIO_BASE');
    expect(el.querySelector<HTMLInputElement>('#co-cotiza-si')!.checked).toBe(true);
  });

  it('el_boton_de_aprobar_no_aparece_en_una_version_propia', async () => {
    const f = await abrir([salario(v2propia)]);
    const el = f.nativeElement as HTMLElement;
    botones(el).find((b) => b.getAttribute('aria-label') === 'Ver versiones de SALARIO_BASE')!.click();
    await esperar(f);
    const etiquetas = botones(el).map((b) => b.getAttribute('aria-label') ?? '');
    expect(etiquetas).not.toContain('Aprobar versi\u00f3n 2 de SALARIO_BASE');
    expect(el.textContent).toContain('Propuesta propia');
  });

  it('una_version_ajena_se_aprueba_y_se_compara_con_la_vigente', async () => {
    const f = await abrir([salario(v2ajena)]);
    const el = f.nativeElement as HTMLElement;
    botones(el).find((b) => b.getAttribute('aria-label') === 'Ver versiones de SALARIO_BASE')!.click();
    await esperar(f);
    expect(el.textContent).toContain('Cotiza');
    expect(el.querySelector('.cmp')?.textContent).toContain('S\u00ed \u2192 No');
    botones(el).find((b) => b.getAttribute('aria-label') === 'Aprobar versi\u00f3n 2 de SALARIO_BASE')!.click();
    const r = http.expectOne(`${url}/versiones/11/aprobar`);
    expect(r.request.method).toBe('POST');
    r.flush({ ...v2ajena, estado: 'Aprobado' });
    await esperar(f);
    http.expectOne(url).flush([salario({ ...v2ajena, estado: 'Aprobado' })]);
    await esperar(f);
  });

  it('el_concepto_de_carrera_se_propone_con_su_origen_y_exige_naturaleza_pago', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    await llenarConcepto(f, el);
    for (const e of EFECTOS) el.querySelector<HTMLInputElement>(`#co-${e}-si`)!.click();
    llenar(el, 'co-origen', 'CarreraProfesional');
    llenar(el, 'co-naturaleza', 'Rebajo');
    pulsar(el, 'Proponer concepto');
    http.expectNone(url);
    await esperar(f);
    expect(el.querySelector('#co-naturaleza-err')?.textContent).toContain('Pago');
    expect(el.querySelector('#co-origen-ayuda')?.textContent).toContain('reservado');
    llenar(el, 'co-naturaleza', 'Pago');
    pulsar(el, 'Proponer concepto');
    const r = http.expectOne(url);
    expect(r.request.body.origen).toBe('CarreraProfesional');
    r.flush(salario(v2ajena));
    await esperar(f);
    http.expectOne(url).flush([]);
    await esperar(f);
  });

  it('si_ya_hay_concepto_de_carrera_no_se_ofrece_otro_y_la_lista_lo_marca', async () => {
    const f = await abrir([{ ...salario(v2ajena), origen: 'CarreraProfesional' }]);
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('tbody tr')?.textContent).toContain('Reservado para los puntos de carrera');
    pulsar(el, 'Nuevo concepto');
    await esperar(f);
    expect([...el.querySelectorAll<HTMLOptionElement>('#co-origen option')].map((o) => o.value)).toEqual(['General', 'SalarioBase', 'SalarioGlobal']);
  });

  it('sin_planilla_configurar_no_se_ofrece_crear', async () => {
    const f = await abrir([], ['planilla.ver']);
    expect(botones(f.nativeElement).some((b) => b.textContent?.includes('Nuevo concepto'))).toBe(false);
  });
});
