import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { environment } from '@env/environment';
import { Autorizacion } from '@core/auth/autorizacion';
import { StepUpService } from '@shared/step-up/step-up.service';
import { SolicitudCarreraComponent } from './solicitud-carrera.component';
import { EstudioCarreraComponent } from './estudio-carrera.component';
import { ResolucionCarreraComponent } from './resolucion-carrera.component';
import { EvaluacionAnualComponent } from './evaluacion-anual.component';
import { SalarioReferenciaComponent } from './salario-referencia.component';
import type { Estudio } from './carrera.service';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };
const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

function configurar(permiso: (p: string) => boolean = () => true) {
  TestBed.configureTestingModule({
    providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: Autorizacion, useValue: { tienePermiso: permiso } }],
  });
  return TestBed.inject(HttpTestingController);
}

const atestados = {
  grados: [
    { id: 1, tipo: 'grado', estadoVerificacion: 'Verificado', carrera: 'Ingenieria', titulo: 'Licenciatura', fechaObtencion: '2020-01-01', fechaReconocimiento: null },
    { id: 2, tipo: 'grado', estadoVerificacion: 'Pendiente', carrera: 'Derecho', titulo: 'Bachillerato', fechaObtencion: '2019-01-01', fechaReconocimiento: null },
  ],
  certificaciones: [], experiencias: [], idiomas: [],
  capacitaciones: [
    { id: 10, tipo: 'capacitacion', estadoVerificacion: 'Verificado', nombre: 'Curso Nuevo', modalidad: 'Presencial', horas: 40, fechaInicio: '2026-01-01', fechaReconocimiento: null },
    { id: 11, tipo: 'capacitacion', estadoVerificacion: 'Verificado', nombre: 'Curso Ya Reconocido', modalidad: 'Presencial', horas: 40, fechaInicio: '2025-01-01', fechaReconocimiento: null },
  ],
};
const miCarrera = { personaId: 7, puntosVigentes: 0, montoReferenciaMensual: 0, proximoVencimiento: null, saldoHoras: [],
  lineaTiempo: [{ id: 5, tipo: 'Capacitacion', origen: 'Local', puntos: 2, monto: 0, rige: '2026-01-01', ultimoDiaPago: null, estado: 'Historico', sinVencimiento: false,
    sinVencimientoEnRevision: false, causaCierre: null, atestadoTipo: 'Capacitacion', atestadoId: 11 },
    { id: 6, tipo: 'Grado', origen: 'Migrado', puntos: 1, monto: 0, rige: '2020-01-01', ultimoDiaPago: '2021-01-01', estado: 'Historico', sinVencimiento: false,
      sinVencimientoEnRevision: false, causaCierre: 'Vencimiento', atestadoTipo: 'GradoAcademico', atestadoId: 1 }] };

describe('SolicitudCarrera', () => {
  let http: HttpTestingController;
  afterEach(() => { http.verify(); vi.useRealTimers(); });

  async function abrir() {
    http = configurar();
    const f = TestBed.createComponent(SolicitudCarreraComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/carrera`).flush(miCarrera);
    await tick(f);
    http.expectOne(`${api}/me/atestados`).flush(atestados);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('solicitud_elige_atestados_verificados_sin_reconocimiento', async () => {
    const f = await abrir();
    const habilitados = Array.from(el(f).querySelectorAll<HTMLInputElement>('input[type="checkbox"][name="atestado"]')).filter((c) => !c.disabled);
    expect(habilitados.map((c) => c.value)).toEqual(['GradoAcademico:1', 'Capacitacion:10']);
    // el pendiente y el ya reconocido se muestran pero no se pueden elegir
    expect(el(f).textContent).toContain('Curso Ya Reconocido');
    expect(el(f).querySelectorAll('input[name="atestado"]:disabled').length).toBe(2);

    habilitados[1].click();
    await tick(f);
    el(f).querySelector<HTMLFormElement>('form[name="solicitud"]')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/carrera/solicitudes`);
    expect(r.request.body.atestados).toEqual([{ tipo: 'Capacitacion', id: 10 }]);
    r.flush({ id: 3, numero: 'SC-000003', estado: 'Recibida', fechaRecibo: '2026-12-20T10:00:00-06:00', rigeEstimado: '2027-01-01', advertencias: ['Falta el comprobante de pago'] });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('SC-000003');
    expect(el(f).textContent).toContain('01/01/2027');
    expect(el(f).querySelector('[data-aviso="advertencia"]')!.textContent).toContain('comprobante');
  });

  it('solicitud_avisa_fecha_limite_si_faltan_15_dias', async () => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date(2026, 5, 20, 12) }); // 20-jun: faltan 10 dias al 30-jun
    const f = await abrir();
    const aviso = el(f).querySelector('[data-aviso="fecha-limite"]');
    expect(aviso).not.toBeNull();
    expect(aviso!.textContent).toContain('30/06/2026');
  });

  it('solicitud_no_avisa_si_faltan_mas_de_15_dias', async () => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date(2026, 4, 1, 12) });
    const f = await abrir();
    expect(el(f).querySelector('[data-aviso="fecha-limite"]')).toBeNull();
  });
});

const estudio: Estudio = {
  solicitudId: 3, numero: 'SC-000003', personaId: 7, estado: 'EnEstudio', origenRequisitos: 'ManualPuestos', puedeAprobar: true, bloqueos: [], pendientes: [],
  items: [
    { codigo: 'GRADO', etiqueta: 'Grado requerido', resultado: 'Cumple', legal: true, detalle: 'Licenciatura', atestadoTipo: null, atestadoId: null },
    { codigo: 'Afinidad', etiqueta: 'Curso Nuevo', resultado: 'PorRevisar', legal: false, detalle: 'Afinidad por revisar', atestadoTipo: 'Capacitacion', atestadoId: 10 },
    { codigo: 'EXP', etiqueta: 'Experiencia', resultado: 'NoCumple', legal: true, detalle: 'Faltan 6 meses', atestadoTipo: null, atestadoId: null },
  ],
  experiencia: { puntos: 0, norma: 'Art. 5' }, calculo: null,
};
const bandeja = [{ id: 3, numero: 'SC-000003', personaId: 7, persona: 'Ana Mora Rojas', unidadId: 1, unidad: 'TI', tipo: 'Ajuste', estado: 'Recibida', fechaRecibo: '2026-12-20T10:00:00-06:00' }];

describe('EstudioCarrera', () => {
  let http: HttpTestingController;
  afterEach(() => http.verify());

  it('estudio_muestra_semaforo', async () => {
    http = configurar();
    const f = TestBed.createComponent(EstudioCarreraComponent);
    await f.whenStable();
    http.expectOne(`${api}/carrera/solicitudes/bandeja`).flush(bandeja);
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Ana Mora Rojas');
    el(f).querySelector<HTMLButtonElement>('button[name="estudiar"]')!.click();
    http.expectOne(`${api}/carrera/solicitudes/3/estudio`).flush(estudio);
    await tick(f);
    f.detectChanges();
    const sem = (c: string) => el(f).querySelectorAll(`[data-semaforo="${c}"]`).length;
    expect(sem('Cumple')).toBe(1);
    expect(sem('PorRevisar')).toBe(1);
    expect(sem('NoCumple')).toBe(1);
    // el item de capacitacion permite capturar el fundamento de afinidad y calcular con el juicio
    const fund = el(f).querySelector<HTMLTextAreaElement>('textarea[name="fundamento-Capacitacion-10"]')!;
    fund.value = 'El curso es afin al puesto'; fund.dispatchEvent(new Event('input'));
    await tick(f);
    const afin = el(f).querySelector<HTMLSelectElement>('select[name="afin-Capacitacion-10"]')!;
    afin.value = 'true'; afin.dispatchEvent(new Event('change'));
    await tick(f);
    el(f).querySelector<HTMLButtonElement>('button[name="calcular"]')!.click();
    const r = http.expectOne(`${api}/carrera/solicitudes/3/estudio/calcular`);
    expect(r.request.body.juicios).toEqual([{ tipo: 'Capacitacion', id: 10, afin: true, fundamento: 'El curso es afin al puesto' }]);
    r.flush({ ...estudio, calculo: { lineas: [], puntosNuevos: 2, valorPunto: 1000, montoReferencia: 2000, global: { decision: 'Aprobable', motivo: 'ok', requiereActualizarReferencia: false, compuesto: null, global: null, excedente: null } } });
    await tick(f);
  });
});

describe('ResolucionCarrera', () => {
  let http: HttpTestingController;
  let abrirVentana: ReturnType<typeof vi.spyOn>;
  beforeEach(() => { abrirVentana = vi.spyOn(window, 'open').mockReturnValue({ opener: null } as unknown as Window); });
  afterEach(() => { http.verify(); vi.restoreAllMocks(); });

  async function abrir(puede = true) {
    http = configurar((p) => p !== 'carrera.resolver' || puede);
    const f = TestBed.createComponent(ResolucionCarreraComponent);
    f.componentRef.setInput('estudio', estudio);
    f.componentRef.setInput('juicios', [{ tipo: 'Capacitacion', id: 10, afin: true, fundamento: 'afin' }]);
    await f.whenStable();
    f.detectChanges();
    return f;
  }
  const btn = (f: { nativeElement: unknown }, n: string) => el(f).querySelector<HTMLButtonElement>(`button[name="${n}"]`)!;

  it('resolucion_pide_stepup_o_firma', async () => {
    let f = await abrir();
    // 1) step-up: pide credencial y la manda como headers
    vi.spyOn(TestBed.inject(StepUpService), 'pedir').mockResolvedValue({ metodo: 'clave', codigo: 'secreta' });
    btn(f, 'aprobar-clave').click(); await tick(f);
    let r = http.expectOne(`${api}/carrera/solicitudes/3/resolver`);
    expect(r.request.headers.get('X-StepUp-Metodo')).toBe('clave');
    expect(r.request.headers.get('X-StepUp-Codigo')).toBe('secreta');
    expect(r.request.body.metodo).toBe('stepup');
    expect(r.request.body.juicios.length).toBe(1);
    r.flush({ id: 3, estado: 'Resuelta', reconocimientos: 1, puntos: 2, rige: '2027-01-01' });
    await tick(f); f.detectChanges();
    expect(el(f).textContent).toContain('Resuelta');
    TestBed.resetTestingModule();

    // 2) firma digital: sin step-up, abre la URL de RUBRICA
    f = await abrir();
    btn(f, 'aprobar-firma').click(); await tick(f);
    r = http.expectOne(`${api}/carrera/solicitudes/3/resolver`);
    expect(r.request.headers.get('X-StepUp-Metodo')).toBeNull();
    expect(r.request.body.metodo).toBe('firma');
    r.flush({ id: 3, estado: 'EnFirma', urlFirma: 'https://rubrica.test/firmar/abc' });
    await tick(f);
    expect(abrirVentana).toHaveBeenCalledWith('https://rubrica.test/firmar/abc', '_blank');
  });

  it('resolucion_deniega_con_motivo_obligatorio', async () => {
    const f = await abrir();
    btn(f, 'denegar').click(); await tick(f); f.detectChanges();
    expect(btn(f, 'confirmar-denegar').disabled).toBe(true);
    const m = el(f).querySelector<HTMLTextAreaElement>('#res-motivo')!;
    m.value = 'No cumple el requisito'; m.dispatchEvent(new Event('input')); await tick(f); f.detectChanges();
    btn(f, 'confirmar-denegar').click(); await tick(f);
    const r = http.expectOne(`${api}/carrera/solicitudes/3/denegar`);
    expect(r.request.body).toEqual({ motivo: 'No cumple el requisito' });
    r.flush({ id: 3, estado: 'Denegada', plazoRecurso: '2026-12-30', diasHabilesRecurso: 3, motivo: 'No cumple el requisito' });
    await tick(f); f.detectChanges();
    expect(el(f).textContent).toContain('30/12/2026');
  });

  it('resolucion_sin_permiso_no_muestra_acciones', async () => {
    const f = await abrir(false);
    expect(el(f).querySelector('button[name="aprobar-clave"]')).toBeNull();
  });
});

function archivoCsv(f: { nativeElement: unknown }, contenido: string) {
  const inp = el(f).querySelector<HTMLInputElement>('input[type="file"]')!;
  const file = new File([contenido], 'datos.csv', { type: 'text/csv' });
  Object.defineProperty(inp, 'files', { value: [file], configurable: true });
  inp.dispatchEvent(new Event('change'));
}

describe('Cargas CSV de carrera', () => {
  let http: HttpTestingController;
  afterEach(() => http.verify());

  it('evaluacion_carga_csv_con_errores', async () => {
    http = configurar();
    const f = TestBed.createComponent(EvaluacionAnualComponent);
    await f.whenStable();
    archivoCsv(f, 'cedula,anio,calificacion\n1,2025,Bueno\n');
    await tick(f); f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="cargar"]')!.click();
    const r = http.expectOne(`${api}/carrera/evaluaciones/cargar`);
    expect(r.request.body instanceof FormData).toBe(true);
    r.flush({ creados: 1, existentes: 0, omitidos: 1, errores: [{ fila: 3, mensaje: 'No existe una persona con la c\u00e9dula 9.' }] });
    await tick(f); f.detectChanges();
    expect(el(f).textContent).toContain('Fila 3');
    expect(el(f).textContent).toContain('No existe una persona');
    expect(el(f).textContent).toContain('Creados');
  });

  it('salario_referencia_carga_csv', async () => {
    http = configurar();
    const f = TestBed.createComponent(SalarioReferenciaComponent);
    await f.whenStable();
    archivoCsv(f, 'cedula,salario_compuesto_total,fecha_corte\n1,500000,2026-06-30\n');
    await tick(f); f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="cargar"]')!.click();
    const r = http.expectOne(`${api}/carrera/salario-referencia/cargar`);
    r.flush({ creados: 1, existentes: 0, omitidos: 0, errores: [] });
    await tick(f); f.detectChanges();
    expect(el(f).textContent).toContain('Creados');
  });
});
