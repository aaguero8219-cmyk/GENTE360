import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ProponerAccionComponent } from './proponer';
import { BandejaAccionesComponent } from './bandeja';
import { SeguimientoAccionesComponent } from './seguimiento';
import { environment } from '@env/environment';
import { StepUpService } from '@shared/step-up/step-up.service';
import { SesionStore } from '@core/auth/sesion.store';

const api = environment.apiBase;
const jwtSeg = (payload: object): string => {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
};
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

function setup() {
  TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting()] });
  return TestBed.inject(HttpTestingController);
}

function escribir(f: { nativeElement: unknown; whenStable(): Promise<unknown> }, id: string, valor: string) {
  const c = el(f).querySelector<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>('#' + id)!;
  c.value = valor;
  c.dispatchEvent(new Event(c instanceof HTMLSelectElement ? 'change' : 'input'));
}

describe('ProponerAccion', () => {
  let http: HttpTestingController;
  beforeEach(() => { http = setup(); });
  afterEach(() => http.verify());

  async function abrir(tipos: { id: number; nombre: string; codigo: string; clase: string }[] = [{ id: 7, nombre: 'Traslado', codigo: 'TRAS', clase: 'Traslado' }]) {
    const f = TestBed.createComponent(ProponerAccionComponent);
    await f.whenStable();
    http.expectOne(`${api}/acciones-personal/tipos-accion`).flush(tipos);
    http.expectOne(x => x.url.startsWith(`${api}/plazas`)).flush({ items: [], total: 0 });
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Sin_datos_no_llama_a_la_api', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Seleccione la persona.');
  });

  it('Propone_con_el_cuerpo_correcto', async () => {
    const f = await abrir();
    escribir(f, 'ap-buscar', 'ana');
    await f.whenStable();
    el(f).querySelector<HTMLButtonElement>('button[name="buscar"]')!.click();
    const lista = http.expectOne(r => r.url.startsWith(`${api}/personas`));
    expect(lista.request.url).toContain('q=ana');
    lista.flush({ items: [{ id: 5, nombre: 'Ana', primerApellido: 'Mora', numeroIdentificacion: '1-1111-1111' }], total: 1, pagina: 1, tamano: 10 });
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="elegir"]')!.click();
    await tick(f);
    f.detectChanges();
    escribir(f, 'ap-tipo', '7');
    escribir(f, 'ap-puesto', 'Profesional 2');
    escribir(f, 'ap-clase', 'P2');
    escribir(f, 'ap-jornada', 'Tiempo completo');
    escribir(f, 'ap-cond', 'Propiedad');
    escribir(f, 'ap-fecha', '2027-01-15');
    escribir(f, 'ap-num', 'AP-9');
    escribir(f, 'ap-just', 'Reorganizaci\u00f3n');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/acciones-personal`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({
      personaId: 5, tipoAccionPersonalId: 7, puesto: 'Profesional 2', clase: 'P2', jornada: 'Tiempo completo', condicion: 'Propiedad',
      fechaEfectiva: '2027-01-15', numeroAccionPersonal: 'AP-9', justificacion: 'Reorganizaci\u00f3n',
    });
    post.flush({ id: 1 });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Acci\u00f3n propuesta');
  });

  it('Prorroga_exige_vigencia_hasta_y_la_envia', async () => {
    const f = await abrir([{ id: 8, nombre: 'Pr\u00f3rroga', codigo: 'PRO', clase: 'Prorroga' }]);
    escribir(f, 'ap-buscar', 'ana');
    await f.whenStable();
    el(f).querySelector<HTMLButtonElement>('button[name="buscar"]')!.click();
    http.expectOne(r => r.url.startsWith(`${api}/personas`))
      .flush({ items: [{ id: 5, nombre: 'Ana', primerApellido: 'Mora', numeroIdentificacion: '1-1111-1111' }], total: 1, pagina: 1, tamano: 10 });
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="elegir"]')!.click();
    await tick(f);
    f.detectChanges();
    escribir(f, 'ap-tipo', '8');
    escribir(f, 'ap-puesto', 'Profesional 2');
    escribir(f, 'ap-clase', 'P2');
    escribir(f, 'ap-jornada', 'Tiempo completo');
    escribir(f, 'ap-cond', 'PlazoFijo');
    escribir(f, 'ap-fecha', '2027-01-15');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('vigencia hasta');

    escribir(f, 'ap-hasta', '2028-01-15');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/acciones-personal`);
    expect(post.request.body.vigenciaHastaDestino).toBe('2028-01-15');
    post.flush({ id: 1 });
    await tick(f);
  });

  it('Muestra_el_error_de_la_API_ante_409', async () => {
    const f = await abrir();
    escribir(f, 'ap-buscar', 'ana');
    await f.whenStable();
    el(f).querySelector<HTMLButtonElement>('button[name="buscar"]')!.click();
    http.expectOne(r => r.url.startsWith(`${api}/personas`)).flush({ items: [{ id: 5, nombre: 'Ana', primerApellido: 'Mora', numeroIdentificacion: 'x' }], total: 1, pagina: 1, tamano: 10 });
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="elegir"]')!.click();
    await tick(f);
    f.detectChanges();
    escribir(f, 'ap-tipo', '7');
    escribir(f, 'ap-puesto', 'P');
    escribir(f, 'ap-clase', 'P2');
    escribir(f, 'ap-jornada', 'J');
    escribir(f, 'ap-cond', 'Interino');
    escribir(f, 'ap-fecha', '2027-01-15');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    http.expectOne(`${api}/acciones-personal`).flush({ error: 'El tipo no tiene cadena de aprobaci\u00f3n.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('no tiene cadena');
  });
});

describe('BandejaAcciones', () => {
  let http: HttpTestingController;
  beforeEach(() => { http = setup(); });
  afterEach(() => http.verify());

  const item = (id: number, clase = 'Traslado', personaNombre = 'Ana Mora') => ({
    id, personaId: 5, personaNombre, unidadId: 3, tipoAccionPersonalId: 7, tipoAccionNombre: 'Traslado',
    nivelActual: 1, fechaEfectiva: '2027-01-15', fechaCreacion: '2026-11-30T10:00:00Z', clase,
  });
  async function abrir(items = [item(1)]) {
    const f = TestBed.createComponent(BandejaAccionesComponent);
    await f.whenStable();
    http.expectOne(r => r.url.startsWith(`${api}/acciones-personal/bandeja`)).flush({ items, total: items.length });
    await tick(f);
    f.detectChanges();
    return f;
  }
  const recargar = async (f: { whenStable(): Promise<unknown> }) => {
    await tick(f);
    http.expectOne(r => r.url.startsWith(`${api}/acciones-personal/bandeja`)).flush({ items: [], total: 0 });
    await tick(f);
  };

  it('Lista_los_pendientes', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('Ana Mora');
    expect(el(f).textContent).toContain('Traslado');
  });

  it('Aprobar_invoca_la_api_y_refresca', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="aprobar"]')!.click();
    const post = http.expectOne(`${api}/acciones-personal/1/aprobar`);
    expect(post.request.method).toBe('POST');
    post.flush({});
    await recargar(f);
  });

  it('Aprobar_ante_409_muestra_el_error', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="aprobar"]')!.click();
    http.expectOne(`${api}/acciones-personal/1/aprobar`).flush({ error: 'Ya no est\u00e1 en el nivel.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Ya no est');
  });

  it('Rechazar_pide_motivo_y_lo_envia', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="rechazar"]')!.click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'No procede';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/acciones-personal/1/rechazar`);
    expect(post.request.body).toEqual({ motivo: 'No procede' });
    post.flush({});
    await recargar(f);
  });

  it('Bandeja_aprueba_en_lote_solo_clases_salariales', async () => {
    const stepUp = vi.spyOn(TestBed.inject(StepUpService), 'post');
    const f = await abrir([item(21, 'AumentoEscala', 'Ana Mora'), item(22, 'ActualizacionInformacion', 'Luis Rojas'), item(23, 'Traslado', 'Eva Solano')]);
    const casillas = el(f).querySelectorAll<HTMLInputElement>('input[name="sel-lote"]');
    expect(casillas.length).toBe(2);
    const lote = el(f).querySelector<HTMLButtonElement>('button[name="aprobar-lote"]')!;
    expect(lote.disabled).toBe(true);
    casillas[0].click();
    casillas[1].click();
    await tick(f);
    f.detectChanges();
    expect(lote.disabled).toBe(false);
    lote.click();
    const post = http.expectOne(`${api}/acciones-personal/aprobar-lote`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ ids: [21, 22] });
    expect(stepUp).toHaveBeenCalledTimes(1);
    post.flush({ resultados: [{ id: 21, codigo: 'aprobada', estado: 'EnAprobacion' }, { id: 22, codigo: 'misma_persona', estado: 'EnAprobacion' }] });
    await recargar(f);
    f.detectChanges();
    const texto = el(f).textContent!;
    expect(texto).toContain('Se aprob\u00f3 1 acci\u00f3n.');
    expect(texto).toContain('Luis Rojas');
    expect(texto).toContain('Separaci\u00f3n de deberes');
    expect(texto).not.toContain('misma_persona');
  });

  it('Bandeja_lote_cancelada_por_categoria_se_explica_y_no_cuenta_como_aprobada', async () => {
    const f = await abrir([item(21, 'AumentoEscala', 'Ana Mora')]);
    el(f).querySelector<HTMLInputElement>('input[name="sel-lote"]')!.click();
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="aprobar-lote"]')!.click();
    http.expectOne(`${api}/acciones-personal/aprobar-lote`).flush({ resultados: [{ id: 21, codigo: 'cancelada_por_categoria', estado: 'Cancelada' }] });
    await recargar(f);
    f.detectChanges();
    const texto = el(f).textContent!;
    expect(texto).toContain('Se aprobaron 0 acciones.');
    expect(texto).toContain('cambi\u00f3 de categor\u00eda');
    expect(texto).not.toContain('cancelada_por_categoria');
  });

  it('Bandeja_lote_con_error_del_servidor_muestra_el_aviso_y_no_se_queda_ocupada', async () => {
    const f = await abrir([item(21, 'AumentoEscala')]);
    el(f).querySelector<HTMLInputElement>('input[name="sel-lote"]')!.click();
    await tick(f);
    f.detectChanges();
    const lote = el(f).querySelector<HTMLButtonElement>('button[name="aprobar-lote"]')!;
    lote.click();
    http.expectOne(`${api}/acciones-personal/aprobar-lote`).flush({}, { status: 500, statusText: 'Error' });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
    expect(lote.disabled).toBe(false);
  });

  it('Bandeja_lote_con_codigo_desconocido_usa_un_mensaje_generico', async () => {
    const f = await abrir([item(21, 'AumentoEscala')]);
    el(f).querySelector<HTMLInputElement>('input[name="sel-lote"]')!.click();
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="aprobar-lote"]')!.click();
    http.expectOne(`${api}/acciones-personal/aprobar-lote`).flush({ resultados: [{ id: 21, codigo: 'otro_codigo', estado: null }] });
    await recargar(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('No se pudo aprobar esta acci\u00f3n.');
    expect(el(f).textContent).not.toContain('otro_codigo');
  });
});

describe('SeguimientoAcciones', () => {
  let http: HttpTestingController;
  beforeEach(() => { http = setup(); });
  afterEach(() => http.verify());

  const sol = (id: number, estado: string) => ({
    id, personaId: 5, tipoAccionPersonalId: 7, puesto: 'Profesional 2', clase: 'P2', especialidad: null, unidadId: null, jornada: 'TC',
    condicion: 'Propiedad', fechaEfectiva: '2027-01-15', numeroAccionPersonal: null, justificacion: null, estado, nivelActual: 2,
    solicitadoPor: 9, fechaCreacion: '2026-11-30T10:00:00Z', fechaResolucion: null, motivoRechazo: null, nombramientoResultanteId: null,
  });
  async function abrir() {
    const f = TestBed.createComponent(SeguimientoAccionesComponent);
    await f.whenStable();
    http.expectOne(`${api}/acciones-personal`).flush([sol(1, 'EnAprobacion'), sol(2, 'Aprobada')]);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Muestra_estado_y_nivel_y_cancelar_solo_en_aprobacion', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('En aprobaci\u00f3n');
    expect(el(f).textContent).not.toContain('EnAprobacion');
    expect(el(f).textContent).toContain('Aprobada');
    expect(el(f).querySelectorAll('button[name="cancelar"]').length).toBe(1);
  });

  it('Ver_cadena_consulta_el_detalle', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="ver"]')!.click();
    http.expectOne(`${api}/acciones-personal/1`).flush({
      solicitud: sol(1, 'EnAprobacion'),
      cadena: [{ orden: 1, aprobadorPersonaId: 11, estado: 'Aprobado', fecha: '2026-12-01T10:00:00Z', motivo: null },
               { orden: 2, aprobadorPersonaId: 12, estado: 'Pendiente', fecha: null, motivo: null }],
    });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Pendiente');
    expect(el(f).textContent).toContain('Cadena de aprobaci');
  });

  it('Cancelar_invoca_la_api_y_recarga', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="cancelar"]')!.click();
    const post = http.expectOne(`${api}/acciones-personal/1/cancelar`);
    expect(post.request.method).toBe('POST');
    post.flush(null);
    await tick(f);
    http.expectOne(`${api}/acciones-personal`).flush([sol(2, 'Aprobada')]);
    await tick(f);
  });
});

describe('SeguimientoAcciones con firma (Inc 14)', () => {
  let http: HttpTestingController;
  beforeEach(() => { http = setup(); });
  afterEach(() => { http.verify(); vi.restoreAllMocks(); });

  const sol = (id: number, estado: string, motivoRechazo: string | null = null) => ({
    id, personaId: 5, tipoAccionPersonalId: 7, puesto: 'Profesional 2', clase: 'P2', especialidad: null, unidadId: null, jornada: 'TC',
    condicion: 'Propiedad', fechaEfectiva: '2027-01-15', numeroAccionPersonal: null, justificacion: null, estado, nivelActual: 1,
    solicitadoPor: 9, fechaCreacion: '2026-11-30T10:00:00Z', fechaResolucion: null, motivoRechazo, nombramientoResultanteId: null,
  });
  const cadena = [{ orden: 1, aprobadorPersonaId: 11, estado: 'Pendiente', fecha: null, motivo: null }];

  async function abrirDetalle(estado: string, firma: unknown, motivo: string | null = null) {
    const f = TestBed.createComponent(SeguimientoAccionesComponent);
    await f.whenStable();
    http.expectOne(`${api}/acciones-personal`).flush([sol(1, estado, motivo)]);
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="ver"]')!.click();
    http.expectOne(`${api}/acciones-personal/1`).flush({ solicitud: sol(1, estado, motivo), cadena, firma });
    await tick(f);
    f.detectChanges();
    return f;
  }
  const firmaEnCurso = {
    codigo: 'ABC', estado: 'EnCurso', urlFirma: 'https://rubrica.test/firmar/ABC',
    avance: { estadoPaquete: 'EnCurso', documentos: [{ orden: 1, estado: 'Pendiente' }] },
  };

  it('EnFirma_muestra_firmar_en_RUBRICA_abre_la_url_y_no_ofrece_aprobar', async () => {
    const ventana = { opener: 'x' } as unknown as Window;
    const abrirVentana = vi.spyOn(window, 'open').mockReturnValue(ventana);
    const f = await abrirDetalle('EnFirma', firmaEnCurso);
    expect(el(f).querySelector('button[name="aprobar"]')).toBeNull();
    expect(el(f).querySelector('button[name="rechazar"]')).not.toBeNull();
    expect(el(f).textContent).toContain('Pendiente');
    el(f).querySelector<HTMLButtonElement>('button[name="firmar"]')!.click();
    expect(abrirVentana).toHaveBeenCalledWith('https://rubrica.test/firmar/ABC', '_blank');
    expect(ventana.opener).toBeNull();
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('a[name="enlace-firma"]')).toBeNull();
  });

  it('EnFirma_con_popup_bloqueado_muestra_el_enlace', async () => {
    vi.spyOn(window, 'open').mockReturnValue(null);
    const f = await abrirDetalle('EnFirma', firmaEnCurso);
    el(f).querySelector<HTMLButtonElement>('button[name="firmar"]')!.click();
    await tick(f);
    f.detectChanges();
    const a = el(f).querySelector<HTMLAnchorElement>('a[name="enlace-firma"]')!;
    expect(a.getAttribute('href')).toBe('https://rubrica.test/firmar/ABC');
  });

  it('EnFirma_actualizar_avance_vuelve_a_consultar_el_detalle', async () => {
    const f = await abrirDetalle('EnFirma', firmaEnCurso);
    el(f).querySelector<HTMLButtonElement>('button[name="actualizar"]')!.click();
    http.expectOne(`${api}/acciones-personal/1`).flush({
      solicitud: sol(1, 'EnFirma'), cadena,
      firma: { ...firmaEnCurso, avance: { estadoPaquete: 'EnCurso', documentos: [{ orden: 1, estado: 'Firmado' }] } },
    });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Firmado');
  });

  it('EnFirma_rechazar_envia_el_motivo', async () => {
    const f = await abrirDetalle('EnFirma', firmaEnCurso);
    el(f).querySelector<HTMLButtonElement>('button[name="rechazar"]')!.click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'No procede';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/acciones-personal/1/rechazar`);
    expect(post.request.body).toEqual({ motivo: 'No procede' });
    post.flush({});
    await tick(f);
    http.expectOne(`${api}/acciones-personal`).flush([sol(1, 'Rechazada')]);
    await tick(f);
  });

  it('FirmadaPendienteAplicar_muestra_el_conflicto_y_aplicar_hace_POST', async () => {
    const f = await abrirDetalle('FirmadaPendienteAplicar', { codigo: 'ABC', estado: 'Firmada', urlFirma: null, avance: null },
      'No se pudo aplicar la acci\u00f3n: el nombramiento resultante se traslapa con otro.');
    expect(el(f).textContent).toContain('se traslapa');
    expect(el(f).querySelector('button[name="aprobar"]')).toBeNull();
    el(f).querySelector<HTMLButtonElement>('button[name="aplicar"]')!.click();
    const post = http.expectOne(`${api}/acciones-personal/1/aplicar`);
    expect(post.request.method).toBe('POST');
    post.flush({});
    await tick(f);
    http.expectOne(`${api}/acciones-personal`).flush([sol(1, 'Aprobada')]);
    await tick(f);
  });

  it('FirmadaPendienteAplicar_aplicar_ante_409_muestra_el_nuevo_motivo', async () => {
    const f = await abrirDetalle('FirmadaPendienteAplicar', null, 'motivo viejo');
    el(f).querySelector<HTMLButtonElement>('button[name="aplicar"]')!.click();
    http.expectOne(`${api}/acciones-personal/1/aplicar`)
      .flush({ error: 'La plaza destino ya est\u00e1 ocupada.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('ya est\u00e1 ocupada');
  });

  it('EnAprobacion_flujo_viejo_no_muestra_firma_y_cancelar_sigue', async () => {
    const f = await abrirDetalle('EnAprobacion', null);
    expect(el(f).querySelector('button[name="firmar"]')).toBeNull();
    expect(el(f).querySelector('button[name="aplicar"]')).toBeNull();
    expect(el(f).querySelectorAll('button[name="cancelar"]').length).toBe(1);
  });
});

describe('SeguimientoAcciones de escala (Inc 38)', () => {
  let http: HttpTestingController;
  beforeEach(() => { localStorage.clear(); http = setup(); });
  afterEach(() => { http.verify(); localStorage.clear(); });

  const sol = (id: number, estado: string, mas = {}) => ({
    id, personaId: 5, tipoAccionPersonalId: 7, puesto: 'Profesional 2', clase: 'P2', especialidad: null, unidadId: null, jornada: 'TC',
    condicion: 'Propiedad', fechaEfectiva: '2027-01-01', numeroAccionPersonal: null, justificacion: null, estado, nivelActual: 0,
    solicitadoPor: 9, fechaCreacion: '2026-12-30T10:00:00Z', fechaResolucion: null, motivoRechazo: null, nombramientoResultanteId: null,
    claseMovimiento: null, escalaNumero: null, ...mas,
  });
  const deEscala = (id: number, estado = 'PendienteEnviar') => sol(id, estado, { claseMovimiento: 'AumentoEscala', escalaNumero: 2 });

  async function abrir(permisos: string[], lista: unknown[] = []) {
    TestBed.inject(SesionStore).entrar(jwtSeg({ sub: '9', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(SeguimientoAccionesComponent);
    await f.whenStable();
    http.expectOne(`${api}/acciones-personal`).flush(lista);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Seguimiento_pendientes_de_enviar_y_enviar_a_firmar', async () => {
    const f = await abrir(['planilla.ver', 'planilla.calcular']);
    escribir(f, 'seg-filtro', 'PendienteEnviar');
    http.expectOne(`${api}/acciones-personal?estado=PendienteEnviar`).flush([deEscala(11), deEscala(12), deEscala(13)]);
    await tick(f);
    f.detectChanges();
    const casillas = el(f).querySelectorAll<HTMLInputElement>('input[name="sel-envio"]');
    expect(casillas.length).toBe(3);
    casillas[0].click();
    casillas[1].click();
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="enviar-firma"]')!.click();
    const post = http.expectOne(`${api}/acciones-personal/enviar`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ ids: [11, 12] });
    post.flush({
      enviadas: [{ id: 11, estado: 'EnAprobacion' }],
      noEnviadas: [{ id: 12, codigo: 'remitente_en_cadena', mensaje: 'Quien env\u00eda la acci\u00f3n est\u00e1 en la cadena de aprobaci\u00f3n y no puede firmarla.' }],
    });
    await tick(f);
    http.expectOne(`${api}/acciones-personal?estado=PendienteEnviar`).flush([deEscala(12), deEscala(13)]);
    await tick(f);
    f.detectChanges();
    const texto = el(f).textContent!;
    expect(texto).toContain('Se envi\u00f3 1 acci\u00f3n a firmar.');
    expect(texto).toContain('est\u00e1 en la cadena de aprobaci\u00f3n y no puede firmarla');
    expect(texto).not.toContain('remitente_en_cadena');
  });

  it('Seguimiento_seleccionar_todas_envia_en_tramos_de_200_y_junta_los_resultados', async () => {
    const lista = Array.from({ length: 450 }, (_, i) => deEscala(i + 1));
    const f = await abrir(['planilla.calcular'], lista);
    const maestra = el(f).querySelector<HTMLInputElement>('input[name="sel-todas"]')!;
    maestra.click();
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelectorAll<HTMLInputElement>('input[name="sel-envio"]:checked').length).toBe(450);
    expect(el(f).querySelector('[data-id="aviso-lotes"]')).not.toBeNull();
    el(f).querySelector<HTMLButtonElement>('button[name="enviar-firma"]')!.click();
    const p1 = http.expectOne(`${api}/acciones-personal/enviar`);
    expect(p1.request.body.ids.length).toBe(200);
    expect(p1.request.body.ids[0]).toBe(1);
    p1.flush({ enviadas: p1.request.body.ids.map((id: number) => ({ id, estado: 'EnAprobacion' })), noEnviadas: [] });
    await tick(f);
    const p2 = http.expectOne(`${api}/acciones-personal/enviar`);
    expect(p2.request.body.ids.length).toBe(200);
    expect(p2.request.body.ids[0]).toBe(201);
    p2.flush({ enviadas: p2.request.body.ids.map((id: number) => ({ id, estado: 'EnAprobacion' })), noEnviadas: [] });
    await tick(f);
    const p3 = http.expectOne(`${api}/acciones-personal/enviar`);
    expect(p3.request.body.ids.length).toBe(50);
    p3.flush({ enviadas: [], noEnviadas: [{ id: 401, codigo: 'sin_cedula', mensaje: '' }] });
    await tick(f);
    http.expectOne(`${api}/acciones-personal`).flush([]);
    await tick(f);
    f.detectChanges();
    const texto = el(f).textContent!;
    expect(texto).toContain('Se enviaron 400 acciones a firmar.');
    expect(texto).toContain('sin c\u00e9dula registrada');
    expect(texto).not.toContain('sin_cedula');
  });

  it('Seguimiento_enviar_con_error_403_muestra_el_aviso_y_permite_reintentar', async () => {
    const f = await abrir(['planilla.calcular'], [deEscala(11)]);
    el(f).querySelector<HTMLInputElement>('input[name="sel-envio"]')!.click();
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="enviar-firma"]')!.click();
    http.expectOne(`${api}/acciones-personal/enviar`).flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    http.expectOne(`${api}/acciones-personal`).flush([deEscala(11)]);
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
    const btn = el(f).querySelector<HTMLButtonElement>('button[name="enviar-firma"]')!;
    expect(btn.disabled).toBe(true); // la recarga limpio la seleccion
    el(f).querySelector<HTMLInputElement>('input[name="sel-envio"]')!.click();
    await tick(f);
    f.detectChanges();
    expect(btn.disabled).toBe(false);
    btn.click();
    http.expectOne(`${api}/acciones-personal/enviar`).flush({ enviadas: [{ id: 11, estado: 'EnAprobacion' }], noEnviadas: [] });
    await tick(f);
    http.expectOne(`${api}/acciones-personal`).flush([]);
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Se envi\u00f3 1 acci\u00f3n a firmar.');
  });

  it('Seguimiento_una_respuesta_vieja_no_pisa_a_la_nueva', async () => {
    const f = await abrir(['planilla.calcular'], [deEscala(1, 'EnAprobacion')]);
    escribir(f, 'seg-filtro', 'PendienteEnviar');
    const lenta = http.expectOne(`${api}/acciones-personal?estado=PendienteEnviar`);
    escribir(f, 'seg-filtro', '');
    const nueva = http.expectOne(`${api}/acciones-personal`);
    nueva.flush([sol(2, 'Aprobada')]);
    await tick(f);
    lenta.flush([deEscala(99)]);
    await tick(f);
    f.detectChanges();
    const filas = el(f).querySelectorAll('#tabla-seguimiento tbody tr');
    expect(filas.length).toBe(1);
    expect(filas[0].textContent).toContain('2');
    expect(el(f).querySelector('input[name="sel-envio"]')).toBeNull();
  });

  it('Seguimiento_no_enviada_sin_mensaje_usa_el_texto_del_codigo', async () => {
    const f = await abrir(['planilla.calcular'], [deEscala(11)]);
    el(f).querySelector<HTMLInputElement>('input[name="sel-envio"]')!.click();
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="enviar-firma"]')!.click();
    http.expectOne(`${api}/acciones-personal/enviar`).flush({ enviadas: [], noEnviadas: [{ id: 11, codigo: 'rubrica_error', mensaje: '' }] });
    await tick(f);
    http.expectOne(`${api}/acciones-personal`).flush([deEscala(11)]);
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('R\u00daBRICA no pudo crear el paquete de firma');
    expect(el(f).textContent).not.toContain('rubrica_error');
  });

  it('Seguimiento_sin_planilla_calcular_no_ofrece_el_filtro', async () => {
    const f = await abrir(['planilla.ver'], [deEscala(11)]);
    expect(el(f).querySelector('#seg-filtro')).toBeNull();
    expect(el(f).querySelector('input[name="sel-envio"]')).toBeNull();
    expect(el(f).querySelector('button[name="enviar-firma"]')).toBeNull();
    expect(el(f).textContent).toContain('Pendiente de enviar');
  });

  it('Seguimiento_muestra_la_columna_escala_y_el_bloque_salario_solo_si_llega', async () => {
    const f = await abrir(['planilla.ver'], [deEscala(1, 'EnAprobacion'), sol(2, 'Aprobada')]);
    const tabla = el(f).querySelector('#tabla-seguimiento')!;
    expect(tabla.querySelector('thead')!.textContent).toContain('Escala');
    const filas = tabla.querySelectorAll('tbody tr');
    expect(filas[0].querySelector('[data-col="escala"]')!.textContent!.trim()).toBe('2');
    expect(filas[1].querySelector('[data-col="escala"]')!.textContent!.trim()).toBe('\u2014');
    expect(tabla.textContent).not.toContain('\u20a1');

    el(f).querySelectorAll<HTMLButtonElement>('button[name="ver"]')[0].click();
    http.expectOne(`${api}/acciones-personal/1`).flush({
      solicitud: deEscala(1, 'EnAprobacion'), cadena: [], firma: null,
      salario: { escalaNumero: 2, resultado: 'AumentoConTraslado', esquemaAnterior: 'Compuesto', esquemaNuevo: 'Global',
        montoAnterior: '1000000.00', montoNuevo: '1050000.00', rigeDesde: '2027-01-01', aplicadoEn: null },
    });
    await tick(f);
    f.detectChanges();
    const bloque = el(f).querySelector('#bloque-salario')!.textContent!;
    expect(bloque).toContain('\u20a11 000 000,00');
    expect(bloque).toContain('\u20a11 050 000,00');
    expect(bloque).toContain('Aumento con traslado a salario global');
    expect(bloque).toContain('01/01/2027');
    expect(bloque).not.toContain('2027-01-01');

    el(f).querySelector<HTMLButtonElement>('button[name="cerrar-detalle"]')!.click();
    await tick(f);
    f.detectChanges();
    el(f).querySelectorAll<HTMLButtonElement>('button[name="ver"]')[0].click();
    http.expectOne(`${api}/acciones-personal/1`).flush({ solicitud: deEscala(1, 'EnAprobacion'), cadena: [], firma: null, salario: null });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('#bloque-salario')).toBeNull();
    expect(el(f).textContent).toContain('Cadena de aprobaci');
  });

  it('Seguimiento_muestra_revertido_y_su_motivo_en_vez_de_aplicado', async () => {
    const f = await abrir(['planilla.ver'], [deEscala(1, 'Aprobada')]);
    el(f).querySelectorAll<HTMLButtonElement>('button[name="ver"]')[0].click();
    http.expectOne(`${api}/acciones-personal/1`).flush({
      solicitud: deEscala(1, 'Aprobada'), cadena: [], firma: null,
      salario: { escalaNumero: 2, resultado: 'Aumento', esquemaAnterior: 'Compuesto', esquemaNuevo: 'Compuesto',
        montoAnterior: '800000.00', montoNuevo: '840000.00', rigeDesde: '2027-07-01', aplicadoEn: '2027-07-02T10:00:00Z',
        anuladoEn: '2027-08-01T10:00:00Z', motivoAnulacion: 'El aumento se revirti\u00f3.' },
    });
    await tick(f);
    f.detectChanges();
    const bloque = el(f).querySelector('#bloque-salario')!.textContent!;
    expect(bloque).toContain('Revertido');
    expect(bloque).toContain('2027-08-01');
    expect(bloque).toContain('El aumento se revirti\u00f3.');
    expect(bloque).not.toContain('Aplicado');
  });

  it('Seguimiento_cancelar_pendiente_de_aplicar_salarial_exige_motivo', async () => {
    const f = await abrir(['planilla.calcular'], [deEscala(1, 'FirmadaPendienteAplicar')]);
    el(f).querySelector<HTMLButtonElement>('button[name="ver"]')!.click();
    http.expectOne(`${api}/acciones-personal/1`).flush({ solicitud: deEscala(1, 'FirmadaPendienteAplicar'), cadena: [], firma: null, salario: null });
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="cancelar-pendiente"]')!.click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'La persona renunci\u00f3';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/acciones-personal/1/cancelar`);
    expect(post.request.body).toEqual({ motivo: 'La persona renunci\u00f3' });
    post.flush(null);
    await tick(f);
    http.expectOne(`${api}/acciones-personal`).flush([]);
    await tick(f);
  });
});
