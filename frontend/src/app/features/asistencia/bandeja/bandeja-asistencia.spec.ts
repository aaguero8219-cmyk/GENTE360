import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaAsistenciaComponent } from './bandeja-asistencia';
import { environment } from '@env/environment';

const api = environment.apiBase;
const B = `${api}/asistencia/solicitudes`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const sol = (id: number, estado = 'Solicitada') => ({
  id, personaId: 7, unidadId: 3, fecha: '2026-12-02', tipo: 'CorreccionMarca', horaEntradaPropuesta: '08:00:00', horaSalidaPropuesta: null,
  motivo: 'Olvid\u00e9 marcar', estado, resueltoPor: null, fechaResolucion: null, motivoResolucion: null,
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
});
