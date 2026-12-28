import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '@env/environment';
import { Autorizacion } from '@core/auth/autorizacion';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { ExpedienteComponent } from '@features/expediente/expediente';
import { atenderDatosFamiliares } from '@features/expediente/expediente.testing';
import { CarreraConfigComponent } from './carrera-config.component';
import { CarreraService, CadenaEstudio, Estudio, LineaTiempo, ModoActivacion } from './carrera.service';
import { EstudioCarreraComponent } from './estudio-carrera.component';
import { NovedadesCarreraComponent } from './novedades-carrera.component';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown>; detectChanges(): void }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); f.detectChanges(); };
const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
const boton = (f: { nativeElement: unknown }, name: string) => el(f).querySelector<HTMLButtonElement>(`button[name="${name}"]`);
function poner(f: { nativeElement: unknown }, sel: string, v: string) {
  const i = el(f).querySelector<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>(sel)!;
  i.value = v;
  i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input'));
}
const parametros = { modoActivacion: 'Completo', regimen: 'ServicioCivil', tipoAprobacionId: null, diasAviso: [90], fechaCorteLey9635: '2018-12-04', mesesValidezSalarioReferencia: 6,
  conservarReciboEnDevolucion: true, plazoDevolucionDias: 12 };

describe('Operacion de carrera (entrega B)', () => {
  let http: HttpTestingController;
  function configurar(permisos: string[] = []) {
    TestBed.configureTestingModule({ providers: [provideRouter([]), proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting(),
      { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } },
      { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: '7' })).asObservable() } }] });
    http = TestBed.inject(HttpTestingController);
  }
  afterEach(() => { atenderDatosFamiliares(http); http.verify(); });

  // ---- Pestana del expediente ----
  async function expediente(permisos: string[], modo: ModoActivacion) {
    configurar(permisos);
    TestBed.inject(CarreraService).modo.set(modo);
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${api}/personas/7/expediente`).flush({
      persona: { id: 7, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-1234-5678', nombre: 'Luis', primerApellido: 'Rodriguez', estado: 'Activo', fechaIngreso: '2017-02-12', fechaBaseAntiguedad: '2017-02-12' },
      fecha: '2026-11-28', nombramientoVigente: null, antiguedad: { anios: 9, meses: 9, semanas: 2, dias: 1, diasTotales: 3600, diasNoComputables: 0 },
      atestados: { grados: 0, certificaciones: 0, capacitaciones: 0, experiencias: 0, idiomas: 0, total: 0, porEstado: {} }, documentos: 0 });
    await tick(f);
    return f;
  }
  const pestana = (f: { nativeElement: unknown }) => el(f).querySelector<HTMLButtonElement>('#tab-carrera');
  const linea = (id: number, x: Partial<LineaTiempo>): LineaTiempo => ({ id, tipo: 'GradoAcademico', origen: 'Migrado', puntos: 5, monto: 11365, rige: '2015-01-01', ultimoDiaPago: '2027-01-01',
    estado: 'Vigente', sinVencimiento: false, sinVencimientoEnRevision: false, causaCierre: null, ...x });

  it('Oculta_sin_permiso', async () => { expect(pestana(await expediente(['carrera.gestionar'], 'Completo'))).toBeNull(); });
  it('Oculta_con_modulo_inactivo', async () => { expect(pestana(await expediente(['carrera.ver'], 'Inactivo'))).toBeNull(); });

  async function abrirCarrera(permisos: string[], lineas: LineaTiempo[]) {
    const f = await expediente(permisos, 'Completo');
    pestana(f)!.click();
    http.expectOne(`${api}/personas/7/carrera`).flush({ personaId: 7, puntosVigentes: 8, montoReferenciaMensual: 18184, proximoVencimiento: '2027-01-01',
      saldoHoras: [{ modalidad: 'Aprovechamiento', horasRecibidas: 130, horasUsadas: 120, horasDisponibles: 10, horasPerdidas: 0 }], lineaTiempo: lineas });
    http.expectOne(`${api}/carrera/parametros`).flush(parametros);
    await tick(f);
    return f;
  }

  it('Muestra_vigentes_historicos_y_saldo_de_horas', async () => {
    const f = await abrirCarrera(['carrera.ver'], [linea(1, {}), linea(2, { estado: 'Historico' })]);
    const t = el(f).textContent!;
    for (const x of ['Vigente', 'Historico', 'Aprovechamiento', '130']) expect(t).toContain(x);
    expect(boton(f, 'marcar')).toBeNull(); // solo consulta
  });

  it('Posterior_al_corte_no_ofrece_la_accion_y_marcar_exige_resolucion_y_documento', async () => {
    const f = await abrirCarrera(['carrera.ver', 'carrera.gestionar'], [linea(1, { rige: '2018-12-04' }), linea(2, { rige: '2018-12-03' }), linea(3, { estado: 'Historico' })]);
    expect(el(f).querySelectorAll('button[name="marcar"]').length).toBe(1);
    boton(f, 'marcar')!.click();
    http.expectOne(`${api}/personas/7/documentos`).flush([{ id: 55, nombre: 'continuidad.pdf' }]);
    await tick(f);
    expect(boton(f, 'confirmar-marca')!.disabled).toBe(true);
    poner(f, '#sv-norma', 'Resolucion 1');
    poner(f, '#sv-doc', '55');
    await tick(f);
    boton(f, 'confirmar-marca')!.click();
    const r = http.expectOne(`${api}/carrera/reconocimientos/2/marcar-sin-vencimiento`);
    expect(r.request.body).toEqual({ normaSustento: 'Resolucion 1', documentoSustentoId: 55 });
    r.flush({ estado: 'EnRevision' });
    await tick(f);
    http.expectOne(`${api}/personas/7/carrera`).flush({ personaId: 7, puntosVigentes: 5, montoReferenciaMensual: 1, proximoVencimiento: null, saldoHoras: [], lineaTiempo: [linea(2, { sinVencimientoEnRevision: true })] });
    http.expectOne(`${api}/carrera/parametros`).flush(parametros);
    await tick(f);
    expect(el(f).textContent).toContain('conservan su vencimiento');
    expect(el(f).querySelector('table .b-av')!.textContent).toContain('En revisi');
  });

  // ---- Novedades ----
  const novedad = (id: number, estadoEntrega: string) => ({ id, cedula: '1-1111-1111', nombre: 'Ana', tipo: 'Alta', puntos: 3, valorPunto: 2273, proporcion: 0.5, monto: 3409.5, fechaEfectiva: '2027-01-01',
    retroactivo: false, estadoEntrega, fechaEntrega: estadoEntrega === 'Entregada' ? '2026-12-27' : null });

  it('novedades_consulta_sin_exportar_y_pide_confirmacion', async () => {
    configurar(['carrera.gestionar']);
    const f = TestBed.createComponent(NovedadesCarreraComponent);
    await f.whenStable();
    http.expectOne(`${api}/carrera/novedades?incluirEntregadas=false`).flush([novedad(1, 'Pendiente')]);
    await tick(f);
    expect(el(f).textContent).toContain('50 %');
    boton(f, 'exportar')!.click();
    await tick(f);
    http.expectNone((r) => r.url.includes('/export')); // aun no
    expect(el(f).textContent).toContain('no saldr');
    boton(f, 'confirmar-exportar')!.click();
    const r = http.expectOne(`${api}/carrera/novedades/export?incluirEntregadas=false`);
    r.flush(null, { status: 500, statusText: 'x' }); // la descarga real necesita un navegador; aqui basta que el error se muestre
    await tick(f);
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
  });

  // ---- Configuracion ----
  it('configuracion_elige_cadena_por_nombre_avisa_si_nadie_resuelve_y_valida_el_plazo', async () => {
    configurar(['carrera.configurar']);
    const f = TestBed.createComponent(CarreraConfigComponent);
    await f.whenStable();
    http.expectOne(`${api}/carrera/parametros`).flush(parametros);
    http.expectOne(`${api}/carrera/reglas`).flush([]);
    http.expectOne(`${api}/carrera/valor-punto`).flush([]);
    http.expectOne(`${api}/carrera/parametros/cadenas`).flush([{ id: 4, nombre: 'Direccion', niveles: 2, ultimoPuedeResolver: false }]);
    await tick(f);
    expect(el(f).querySelector<HTMLInputElement>('#cp-plazo')!.value).toBe('12');
    poner(f, '#cp-tipo', '4');
    poner(f, '#cp-plazo', '91');
    await tick(f);
    expect(el(f).textContent).toContain('ninguna solicitud nueva');
    const enviar = () => el(f).querySelector('form[name="parametros"]')!.dispatchEvent(new Event('submit'));
    enviar();
    await tick(f);
    http.expectNone({ method: 'PUT' });
    expect(el(f).textContent).toContain('de 1 a 90');
    poner(f, '#cp-plazo', '15');
    await tick(f);
    enviar();
    const r = http.expectOne({ method: 'PUT', url: `${api}/carrera/parametros` });
    expect(r.request.body).toEqual(expect.objectContaining({ tipoAprobacionId: 4, plazoDevolucionDias: 15, conservarReciboEnDevolucion: true }));
    r.flush({ ...parametros, tipoAprobacionId: 4 });
    await tick(f);
  });

  // ---- Cadena en el estudio ----
  async function estudio(permisos: string[], cadena: CadenaEstudio | null) {
    configurar(permisos);
    const f = TestBed.createComponent(EstudioCarreraComponent);
    await f.whenStable();
    http.expectOne(`${api}/carrera/solicitudes/bandeja`).flush(bandeja);
    await tick(f);
    boton(f, 'estudiar')!.click();
    http.expectOne(`${api}/carrera/solicitudes/3/estudio`).flush(caso(cadena));
    await tick(f);
    return f;
  }
  const bandeja = [{ id: 3, numero: 'SC-000003', personaId: 7, persona: 'Ana', unidadId: null, unidad: null, tipo: 'Ajuste', estado: 'EnEstudio', fechaRecibo: '2026-12-20T10:00:00-06:00', leCorresponde: true }];
  const caso = (cadena: CadenaEstudio | null): Estudio => ({ solicitudId: 3, numero: 'SC-000003', personaId: 7, estado: 'EnEstudio', origenRequisitos: 'ManualVigente', puedeAprobar: true, bloqueos: [], pendientes: [], items: [],
    experiencia: { puntos: 0, norma: 'x' }, plazoDevolucionDias: 12, cadena,
    calculo: { lineas: [], puntosNuevos: 3, valorPunto: 2273, montoReferencia: 6819, global: { decision: 'Permite', motivo: 'ok', requiereActualizarReferencia: false, compuesto: null, global: null, excedente: null } } });
  const pasos = (primero: string) => [{ orden: 1, aprobador: 'Jefa', estado: primero, fecha: null, motivo: null, esResolucion: false }, { orden: 2, aprobador: 'Director', estado: 'Pendiente', fecha: null, motivo: null, esResolucion: true }];

  it('aprobador_sin_permisos_ve_el_monto_y_aprueba_su_paso', async () => {
    const f = await estudio(['carrera.ver'], { pasos: pasos('Pendiente'), meCorresponde: true, listaParaResolver: false, puedoResolver: false });
    expect(el(f).textContent).toContain('Le corresponde aprobar este paso');
    expect(boton(f, 'calcular')).toBeNull();
    boton(f, 'aprobar-paso')!.click();
    const r = http.expectOne(`${api}/carrera/solicitudes/3/pasos/aprobar`);
    expect(r.request.body).toEqual({ puntosVistos: 3 });
    r.flush({ orden: 1, listaParaResolver: true });
    await tick(f);
    http.expectOne(`${api}/carrera/solicitudes/bandeja`).flush(bandeja);
    await tick(f);
    http.expectOne(`${api}/carrera/solicitudes/3/estudio`).flush(caso({ pasos: pasos('Aprobado'), meCorresponde: false, listaParaResolver: true, puedoResolver: false }));
    await tick(f);
    expect(el(f).textContent).toContain('lista para la resoluci');
    expect(boton(f, 'aprobar-paso')).toBeNull();
  });

  it('resolutor_espera_los_pasos_previos_y_un_ajeno_a_la_cadena_no_resuelve', async () => {
    const f = await estudio(['carrera.resolver'], { pasos: pasos('Pendiente'), meCorresponde: false, listaParaResolver: false, puedoResolver: true });
    expect(boton(f, 'aprobar-clave')!.disabled).toBe(true);
    expect(boton(f, 'denegar')!.disabled).toBe(false);
    TestBed.resetTestingModule();
    const g = await estudio(['carrera.resolver'], { pasos: pasos('Aprobado'), meCorresponde: false, listaParaResolver: true, puedoResolver: false });
    expect(boton(g, 'aprobar-clave')).toBeNull();
  });

  it('devolver_propone_el_plazo_de_la_institucion', async () => {
    const f = await estudio(['carrera.gestionar'], null);
    expect(el(f).querySelector<HTMLInputElement>('#dev-plazo')!.value).toBe('12');
  });
});
