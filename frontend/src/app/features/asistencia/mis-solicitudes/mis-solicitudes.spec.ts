import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { MisSolicitudesAsistenciaComponent } from './mis-solicitudes';
import { environment } from '@env/environment';

const api = environment.apiBase;
const B = `${api}/me/asistencia/solicitudes`;
const M = `${api}/me/asistencia/motivos`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const sol = (id: number, estado: string) => ({
  id, personaId: 7, fecha: '2026-12-02', tipo: 'CorreccionMarca', horaEntradaPropuesta: '08:00:00', horaSalidaPropuesta: null,
  motivo: 'Olvid\u00e9 marcar', estado, resueltoPor: null, fechaResolucion: null, motivoResolucion: null,
});
const motivos = [
  { id: 5, nombre: 'Cita m\u00e9dica', aplicaA: ['JustificacionTardia', 'JustificacionAusencia'] },
  { id: 6, nombre: 'Tr\u00e1mite', aplicaA: ['JustificacionSalidaTemprana'] },
];

describe('MisSolicitudesAsistencia', () => {
  let http: HttpTestingController;
  let queryParams: Record<string, string>;
  beforeEach(() => {
    queryParams = {};
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: ActivatedRoute, useFactory: () => ({ snapshot: { queryParamMap: convertToParamMap(queryParams) } }) }] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const q = (f: { nativeElement: unknown }, s: string) => el(f).querySelector<HTMLInputElement>(s);
  function poner(f: { nativeElement: unknown }, sel: string, v: string) {
    const i = q(f, sel)!;
    i.value = v;
    i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
  }

  async function abrir(lista: object[] = [sol(1, 'Solicitada')]) {
    const f = TestBed.createComponent(MisSolicitudesAsistenciaComponent);
    await f.whenStable();
    http.expectOne(B).flush(lista);
    http.expectOne(M).flush(motivos);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Lista_las_solicitudes_propias', async () => {
    const f = await abrir([sol(1, 'Solicitada'), sol(2, 'Rechazada')]);
    expect(el(f).querySelectorAll('tbody tr').length).toBe(2);
    expect(el(f).textContent).toContain('Correcci\u00f3n de marca');
  });

  it('Ofrece_los_cuatro_tipos', async () => {
    const f = await abrir([]);
    const valores = Array.from(el(f).querySelectorAll<HTMLOptionElement>('#tipo option')).map(o => o.value);
    expect(valores).toEqual(['CorreccionMarca', 'JustificacionTardia', 'JustificacionSalidaTemprana', 'JustificacionAusencia']);
  });

  it('Crea_una_correccion_con_hora_propuesta', async () => {
    const f = await abrir([]);
    poner(f, '#fecha', '2026-12-02');
    poner(f, '#hora-entrada', '08:00');
    poner(f, '#motivo', 'Olvid\u00e9 marcar');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(B);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ tipo: 'CorreccionMarca', fecha: '2026-12-02', horaEntradaPropuesta: '08:00', motivo: 'Olvid\u00e9 marcar' });
    r.flush(sol(3, 'Solicitada'));
    await tick(f);
    http.expectOne(B).flush([sol(3, 'Solicitada')]);
    await tick(f);
  });

  it('Una_justificacion_envia_motivoId_y_no_horas', async () => {
    const f = await abrir([]);
    poner(f, '#tipo', 'JustificacionAusencia');
    f.detectChanges();
    await tick(f);
    expect(q(f, '#hora-entrada')).toBeNull();
    poner(f, '#fecha', '2026-12-03');
    poner(f, '#motivo-id', '5');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(B);
    expect(r.request.body).toEqual({ tipo: 'JustificacionAusencia', fecha: '2026-12-03', motivoId: 5 });
    r.flush(sol(4, 'Solicitada'));
    await tick(f);
    http.expectOne(B).flush([]);
    await tick(f);
  });

  it('El_selector_de_motivo_se_filtra_por_AplicaA_del_tipo', async () => {
    const f = await abrir([]);
    poner(f, '#tipo', 'JustificacionTardia');
    f.detectChanges();
    const ids = Array.from(el(f).querySelectorAll<HTMLOptionElement>('#motivo-id option')).map(o => o.textContent!.trim()).filter(t => t && !t.startsWith('Seleccione'));
    expect(ids).toEqual(['Cita m\u00e9dica']);
    poner(f, '#tipo', 'JustificacionSalidaTemprana');
    f.detectChanges();
    const ids2 = Array.from(el(f).querySelectorAll<HTMLOptionElement>('#motivo-id option')).map(o => o.textContent!.trim()).filter(t => t && !t.startsWith('Seleccione'));
    expect(ids2).toEqual(['Tr\u00e1mite']);
  });

  it('Una_justificacion_sin_motivo_no_llama_al_API', async () => {
    const f = await abrir([]);
    poner(f, '#tipo', 'JustificacionTardia');
    f.detectChanges();
    poner(f, '#fecha', '2026-12-03');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
  });

  it('Sube_el_adjunto_a_la_solicitud_creada', async () => {
    const f = await abrir([]);
    poner(f, '#tipo', 'JustificacionAusencia');
    f.detectChanges();
    await tick(f);
    poner(f, '#fecha', '2026-12-03');
    poner(f, '#motivo-id', '5');
    const input = q(f, '#adjunto')!;
    Object.defineProperty(input, 'files', { value: [new File([new Uint8Array([1, 2, 3])], 'constancia.pdf', { type: 'application/pdf' })] });
    input.dispatchEvent(new Event('change'));
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    http.expectOne(B).flush(sol(9, 'Solicitada'));
    await tick(f);
    const r = http.expectOne(`${B}/9/adjuntos`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body instanceof FormData).toBe(true);
    expect(((r.request.body as FormData).get('archivo') as File).name).toBe('constancia.pdf');
    r.flush({});
    await tick(f);
    http.expectOne(B).flush([]);
    await tick(f);
  });

  it('Valida_sin_llamar_al_API', async () => {
    const f = await abrir([]);
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
  });

  it('Cancelar_solo_en_Solicitada_y_llama_al_API', async () => {
    const f = await abrir([sol(1, 'Solicitada'), sol(2, 'Aprobada')]);
    expect(el(f).querySelectorAll('button[name="cancelar"]').length).toBe(1);
    q(f, 'button[name="cancelar"]')!.click();
    const r = http.expectOne(`${B}/1/cancelar`);
    expect(r.request.method).toBe('POST');
    r.flush(sol(1, 'Cancelada'));
    await tick(f);
    http.expectOne(B).flush([]);
    await tick(f);
  });

  it('Muestra_el_nombre_del_motivo_y_el_detalle_solo_si_es_distinto', async () => {
    const f = await abrir([
      { ...sol(1, 'Solicitada'), tipo: 'JustificacionAusencia', motivo: 'Control en el EBAIS', motivoId: 5, motivoNombre: 'Cita m\u00e9dica' },
      { ...sol(2, 'Aprobada'), tipo: 'JustificacionAusencia', motivo: 'Tr\u00e1mite', motivoId: 6, motivoNombre: 'Tr\u00e1mite' },
    ]);
    const filas = el(f).querySelectorAll('tbody tr');
    expect(filas[0].querySelector('b')?.textContent).toBe('Cita m\u00e9dica');
    expect(filas[0].textContent).toContain('Control en el EBAIS');
    expect(filas[1].textContent!.split('Tr\u00e1mite').length - 1).toBe(1);   // sin repetir
  });

  async function abrirCon(params: Record<string, string>) {
    queryParams = params;
    const f = TestBed.createComponent(MisSolicitudesAsistenciaComponent);
    await f.whenStable();
    http.expectOne(B).flush([]);
    http.expectOne(M).flush(motivos);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Atajo_desde_mi_asistencia_preselecciona_tipo_y_fecha', async () => {
    const f = await abrirCon({ tipo: 'JustificacionAusencia', fecha: '2026-12-01' });
    expect(q(f, '#tipo-solicitud, select')!.value).toBe('JustificacionAusencia');
    expect(q(f, 'input[type="date"]')!.value).toBe('2026-12-01');
    // Solo los motivos que aplican a la ausencia.
    expect(el(f).textContent).toContain('Cita m\u00e9dica');
    expect(el(f).textContent).not.toContain('Tr\u00e1mite');
  });

  it('Atajo_con_valores_ajenos_se_ignora', async () => {
    const f = await abrirCon({ tipo: 'Borrar', fecha: '1/12/2026' });
    expect(q(f, 'select')!.value).toBe('CorreccionMarca');
    expect(q(f, 'input[type="date"]')!.value).toBe('');
  });
});
