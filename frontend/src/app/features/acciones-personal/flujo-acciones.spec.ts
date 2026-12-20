import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ProponerAccionComponent } from './proponer';
import { BandejaAccionesComponent } from './bandeja';
import { SeguimientoAccionesComponent } from './seguimiento';
import { environment } from '@env/environment';

const api = environment.apiBase;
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

  const item = (id: number) => ({
    id, personaId: 5, personaNombre: 'Ana Mora', unidadId: 3, tipoAccionPersonalId: 7, tipoAccionNombre: 'Traslado',
    nivelActual: 1, fechaEfectiva: '2027-01-15', fechaCreacion: '2026-11-30T10:00:00Z',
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
    expect(el(f).textContent).toContain('EnAprobacion');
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
