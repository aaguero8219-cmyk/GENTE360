import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { environment } from '@env/environment';
import { Autorizacion } from '@core/auth/autorizacion';
import { RecursoCarreraComponent } from './recurso-carrera.component';
import { SimuladorCarreraComponent } from './simulador-carrera.component';
import { ConstanciaCarreraComponent } from './constancia-carrera.component';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };
const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

function configurar(query: Record<string, string> = {}) {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Autorizacion, useValue: { tienePermiso: () => true } },
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query), paramMap: convertToParamMap({}) } } }],
  });
  return TestBed.inject(HttpTestingController);
}
const escribir = async (f: { whenStable(): Promise<unknown> }, e: HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement, v: string) => {
  e.value = v; e.dispatchEvent(new Event(e instanceof HTMLSelectElement ? 'change' : 'input')); await tick(f);
};

describe('RecursoCarrera', () => {
  let http: HttpTestingController;
  afterEach(() => { http.verify(); vi.useRealTimers(); });

  it('recurso_en_linea_dentro_de_plazo', async () => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date(2026, 11, 28, 12) });
    http = configurar({ solicitud: '3', plazo: '2026-12-30' });
    const f = TestBed.createComponent(RecursoCarreraComponent);
    await f.whenStable(); f.detectChanges();
    // muestra el plazo y no advierte extemporaneidad
    expect(el(f).textContent).toContain('30/12/2026');
    expect(el(f).querySelector('[data-aviso="extemporaneo"]')).toBeNull();
    await escribir(f, el(f).querySelector<HTMLSelectElement>('select[name="tipo"]')!, 'Apelacion');
    await escribir(f, el(f).querySelector<HTMLTextAreaElement>('textarea[name="motivo"]')!, 'El curso si es afin al puesto');
    el(f).querySelector<HTMLFormElement>('form[name="recurso"]')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/carrera/solicitudes/3/recurso`);
    expect(r.request.body).toEqual({ tipo: 'Apelacion', motivo: 'El curso si es afin al puesto' });
    r.flush({ id: 9, solicitudId: 3, tipo: 'Apelacion', fecha: '2026-12-28', plazo: '2026-12-30', extemporaneo: false, resultado: null });
    await tick(f); f.detectChanges();
    expect(el(f).textContent).toContain('Recurso presentado');
    expect(el(f).textContent).toContain('30/12/2026');
  });

  it('recurso_avisa_si_el_plazo_vencio', async () => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date(2026, 11, 31, 12) });
    http = configurar({ solicitud: '3', plazo: '2026-12-30' });
    const f = TestBed.createComponent(RecursoCarreraComponent);
    await f.whenStable(); f.detectChanges();
    expect(el(f).querySelector('[data-aviso="extemporaneo"]')).not.toBeNull();
  });
});

describe('SimuladorCarrera', () => {
  let http: HttpTestingController;
  afterEach(() => http.verify());

  it('simulador_muestra_estimado_y_aclaracion', async () => {
    http = configurar();
    const f = TestBed.createComponent(SimuladorCarreraComponent);
    await f.whenStable(); f.detectChanges();
    // sin resultado aun no hay aviso de simulacion calculada
    expect(el(f).querySelector('[data-resultado]')).toBeNull();
    el(f).querySelector<HTMLButtonElement>('button[name="agregar-curso"]')!.click();
    await tick(f); f.detectChanges();
    await escribir(f, el(f).querySelector<HTMLInputElement>('input[name="curso-horas-0"]')!, '40');
    el(f).querySelector<HTMLFormElement>('form[name="simulador"]')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/carrera/simular`);
    expect(r.request.body.cursos).toEqual([{ modalidad: 'Aprovechamiento', horas: 40, nombre: null }]);
    expect(r.request.body.grados).toEqual([]);
    r.flush({ esSimulacion: true, noEsReconocimiento: true, aviso: 'Esta es solo una simulacion: NO es un reconocimiento.', personaId: 7, tipo: 'Ajuste',
      fechaRecibo: '2026-12-28', puntos: 2, valorPunto: 1000, proporcion: 1, montoReferenciaMensual: 2000, rige: '2027-01-01', vencimiento: '2033-12-31',
      saldo: [{ modalidad: 'Aprovechamiento', horasSobrantes: 8 }],
      lineas: [{ atestadoTipo: 'Capacitacion', nombre: 'Curso de Aprovechamiento', puntos: 2, horasSobrantes: 8, causa: null, rige: '2027-01-01', ultimoDiaPago: '2033-12-31', norma: 'Art. 5' }] });
    await tick(f); f.detectChanges();
    const t = el(f).textContent!;
    expect(t).toContain('01/01/2027');
    expect(t).toContain('31/12/2033');
    expect(el(f).querySelector('[data-resultado="monto"]')!.textContent).toMatch(/2\D?000/);
    expect(el(f).querySelector('[data-resultado="puntos"]')!.textContent).toContain('2');
    expect(el(f).querySelector('[data-aviso="no-reconocimiento"]')!.textContent).toContain('NO es un reconocimiento');
  });
});

describe('ConstanciaCarrera', () => {
  let http: HttpTestingController;
  afterEach(() => http.verify());

  const linea = (id: number, tipo: string, puntos: number, rige: string, estado: string) =>
    ({ id, tipo, origen: 'Local', puntos, monto: 5000, rige, ultimoDiaPago: null, estado, sinVencimiento: false, sinVencimientoEnRevision: false, causaCierre: null });

  it('constancia_separa_pre_y_post_9635', async () => {
    http = configurar();
    const f = TestBed.createComponent(ConstanciaCarreraComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/carrera`).flush({ personaId: 7, puntosVigentes: 6, montoReferenciaMensual: 30000, proximoVencimiento: null, saldoHoras: [],
      lineaTiempo: [linea(1, 'Grado', 3, '2015-01-01', 'Historico'), linea(2, 'Capacitacion', 2, '2020-02-01', 'Vigente'), linea(3, 'Capacitacion', 4, '2021-02-01', 'Vigente'),
        linea(4, 'Capacitacion', 9, '2022-02-01', 'Anulado')] });
    http.expectOne(`${api}/carrera/parametros`).flush({ modoActivacion: 'Completo', regimen: null, tipoAprobacionId: null, diasAviso: [], fechaCorteLey9635: '2018-12-04', mesesValidezSalarioReferencia: 12 });
    await tick(f); f.detectChanges();
    const pre = el(f).querySelector('[data-bloque="pre"]')!;
    const post = el(f).querySelector('[data-bloque="post"]')!;
    expect(pre.querySelectorAll('[data-linea]').length).toBe(1);
    expect(post.querySelectorAll('[data-linea]').length).toBe(2);
    expect(pre.querySelector('[data-total]')!.textContent).toContain('3');
    expect(post.querySelector('[data-total]')!.textContent).toContain('6');
    // nunca montos en la constancia
    expect(el(f).textContent).not.toMatch(/5\D?000/);

    el(f).querySelector<HTMLButtonElement>('button[name="emitir"]')!.click();
    const r = http.expectOne(`${api}/me/constancias`);
    expect(r.request.body).toEqual({ tipo: 'CarreraProfesional' });
    r.flush({ id: 4, numero: 'CP-0004', codigo: 'ABC-123', tipo: 'CarreraProfesional', fechaEmision: '2026-12-28' });
    await tick(f); f.detectChanges();
    expect(el(f).textContent).toContain('ABC-123');
    expect(el(f).querySelector<HTMLAnchorElement>('a[data-verificacion]')!.getAttribute('href')).toContain('/verificar/ABC-123');
  });
});
