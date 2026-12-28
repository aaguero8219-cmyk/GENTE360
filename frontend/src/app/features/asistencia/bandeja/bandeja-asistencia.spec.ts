import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaAsistenciaComponent } from './bandeja-asistencia';
import { environment } from '@env/environment';
import { ApiService } from '@core/api/api';

const api = environment.apiBase;
const B = `${api}/asistencia/solicitudes`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const sol = (id: number, estado = 'Solicitada') => ({
  id, personaId: 7, unidadId: 3, fecha: '2026-12-02', tipo: 'CorreccionMarca', horaEntradaPropuesta: '08:00:00', horaSalidaPropuesta: null,
  motivo: 'Olvid\u00e9 marcar', estado, resueltoPor: null, fechaResolucion: null, motivoResolucion: null,
});

const ctx = (id: number) => ({
  solicitud: sol(id), personaNombre: 'Ana P\u00e9rez Mora',
  dia: { estado: 'Tardia', fuente: 'Snapshot', horaEntradaEfectiva: '07:50:00', horaSalidaEfectiva: null, minutosTarde: 20, minutosSalidaTemprana: null, cobertura: null, justificado: false },
  jornada: { entradaEsperada: '07:30:00', salidaEsperada: '16:00:00', toleranciaEntradaMinutos: 10, toleranciaSalidaMinutos: 10 },
  marcas: [{ id: 5, tipo: 'Entrada', origen: 'Movil', momento: '2026-12-02T13:50:00+00:00', latitud: 9.94, longitud: -84.08, exactitudMetros: 20, dentroDelSitio: false, sitioTrabajoId: 1, distanciaMetros: 1112 }],
  sitio: { id: 1, nombre: 'Sede', latitud: 9.93, longitud: -84.08, radioMetros: 150 }, ubicacion: 'Fuera',
  adjuntos: [{ id: 9, nombre: 'constancia.pdf', tamanoBytes: 2048 }],
});

describe('BandejaAsistencia', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const boton = (f: { nativeElement: unknown }, n: string) => el(f).querySelector<HTMLButtonElement>(`button[name="${n}"]`)!;

  async function abrir(lista: object[] = [sol(1)]) {
    const f = TestBed.createComponent(BandejaAsistenciaComponent);
    await f.whenStable();
    const r = http.expectOne(`${B}?estado=Solicitada`);
    expect(r.request.method).toBe('GET');
    r.flush(lista);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Lista_las_solicitudes_pendientes', async () => {
    const f = await abrir([sol(1), sol(2)]);
    expect(el(f).querySelectorAll('tbody tr').length).toBe(2);
    expect(el(f).textContent).toContain('Correcci\u00f3n de marca');
    expect(el(f).textContent).toContain('2026-12-02');
  });

  it('Aprobar_envia_POST_con_cuerpo_vacio_y_recarga', async () => {
    const f = await abrir();
    boton(f, 'aprobar').click();
    const r = http.expectOne(`${B}/1/aprobar`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({});
    r.flush(sol(1, 'Aprobada'));
    await tick(f);
    http.expectOne(`${B}?estado=Solicitada`).flush([]);
    await tick(f);
  });

  it('Rechazar_sin_motivo_no_llama_al_API', async () => {
    const f = await abrir();
    boton(f, 'rechazar').click();
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    http.expectNone(`${B}/1/rechazar`);
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
  });

  it('Rechazar_con_motivo_envia_MotivoResolucion', async () => {
    const f = await abrir();
    boton(f, 'rechazar').click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'Sin respaldo';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${B}/1/rechazar`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ motivoResolucion: 'Sin respaldo' });
    r.flush(sol(1, 'Rechazada'));
    await tick(f);
    http.expectOne(`${B}?estado=Solicitada`).flush([]);
    await tick(f);
  });

  it('Un_409_de_no_autoaprobacion_se_muestra', async () => {
    const f = await abrir();
    boton(f, 'aprobar').click();
    http.expectOne(`${B}/1/aprobar`).flush({ error: 'No puede resolver su propia solicitud.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')!.textContent).toContain('No puede resolver su propia solicitud.');
  });

  it('Un_403_en_la_carga_muestra_sin_permiso', async () => {
    const f = TestBed.createComponent(BandejaAsistenciaComponent);
    await f.whenStable();
    http.expectOne(`${B}?estado=Solicitada`).flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('No tiene permiso');
  });

  it('Es_la_vista_del_aprobador_y_se_distingue_de_la_del_funcionario', async () => {
    const f = await abrir();
    expect(el(f).querySelector('.bandeja-aprobador')).not.toBeNull();
    expect(el(f).textContent).toContain('Vista de jefatura');
  });

  it('Historial_pide_historico_y_no_ofrece_aprobar_ni_rechazar', async () => {
    const f = await abrir();
    boton(f, 'vista-historico').click();
    const r = http.expectOne(`${B}?historico=true`);
    r.flush([{ ...sol(3, 'Aprobada'), resueltoPor: '12', fechaResolucion: '2026-12-03T15:00:00+00:00', motivoResolucion: 'Conforme' }]);
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelectorAll('tbody tr').length).toBe(1);
    expect(el(f).textContent).toContain('Aprobada');
    expect(el(f).textContent).toContain('Conforme');
    expect(boton(f, 'aprobar')).toBeNull();
    expect(boton(f, 'rechazar')).toBeNull();
    // Volver a pendientes recarga con el filtro de pendientes.
    boton(f, 'vista-pendientes').click();
    http.expectOne(`${B}?estado=Solicitada`).flush([sol(1)]);
    await tick(f);
    f.detectChanges();
    expect(boton(f, 'aprobar')).not.toBeNull();
  });

  it('Abrir_una_solicitud_muestra_la_tarjeta_de_contexto_real', async () => {
    const f = await abrir();
    boton(f, 'abrir').click();
    const r = http.expectOne(`${B}/1/contexto`);
    expect(r.request.method).toBe('GET');
    r.flush(ctx(1));
    await tick(f);
    f.detectChanges();
    const card = el(f).querySelector('.ctx-card')!;
    expect(card).not.toBeNull();
    const txt = card.textContent!;
    expect(txt).toContain('Ana P\u00e9rez Mora');
    expect(txt).toContain('Tard\u00eda');
    expect(txt).toContain('07:30');
    expect(txt).toContain('Tolerancia');
    expect(txt).toContain('Entrada');
    expect(txt).toContain('1112 m');
    expect(txt).toContain('Fuera del sitio');
    expect(txt).toContain('Sede');
    expect(txt).toContain('constancia.pdf');
  });

  it('Descargar_un_adjunto_usa_el_endpoint_de_la_bandeja', async () => {
    const descargar = vi.spyOn(TestBed.inject(ApiService), 'descargar').mockResolvedValue(undefined);
    const f = await abrir();
    boton(f, 'abrir').click();
    http.expectOne(`${B}/1/contexto`).flush(ctx(1));
    await tick(f);
    f.detectChanges();
    boton(f, 'adjunto').click();
    expect(descargar).toHaveBeenCalledWith('/asistencia/solicitudes/1/adjuntos/9', 'constancia.pdf');
  });

  it('Aprobar_desde_el_contexto_envia_POST_y_recarga_cerrando_la_tarjeta', async () => {
    const f = await abrir();
    boton(f, 'abrir').click();
    http.expectOne(`${B}/1/contexto`).flush(ctx(1));
    await tick(f);
    f.detectChanges();
    boton(f, 'aprobar-ctx').click();
    const r = http.expectOne(`${B}/1/aprobar`);
    expect(r.request.method).toBe('POST');
    r.flush(sol(1, 'Aprobada'));
    await tick(f);
    http.expectOne(`${B}?estado=Solicitada`).flush([]);
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('.ctx-card')).toBeNull();
  });

  it('Un_error_al_cargar_el_contexto_se_muestra', async () => {
    const f = await abrir();
    boton(f, 'abrir').click();
    http.expectOne(`${B}/1/contexto`).flush({ error: 'x' }, { status: 404, statusText: 'Not Found' });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
    expect(el(f).querySelector('.ctx-card')).toBeNull();
  });

  it('Muestra_nombre_de_la_persona_y_del_motivo', async () => {
    const f = await abrir([
      { ...sol(1), tipo: 'JustificacionAusencia', motivo: 'Control en el EBAIS', motivoId: 5, motivoNombre: 'Cita m\u00e9dica', personaNombre: 'Ana P\u00e9rez Mora' },
      sol(2),
    ]);
    const filas = el(f).querySelectorAll('tbody tr');
    expect(filas[0].textContent).toContain('Ana P\u00e9rez Mora');
    expect(filas[0].textContent).not.toContain('#7');
    expect(filas[0].querySelector('b')?.textContent).toBe('Cita m\u00e9dica');
    expect(filas[0].textContent).toContain('Control en el EBAIS');
    expect(filas[1].textContent).toContain('#7');   // sin nombre (respuesta vieja) cae al id
  });
});
