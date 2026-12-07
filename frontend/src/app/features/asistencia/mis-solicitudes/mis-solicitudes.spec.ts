import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MisSolicitudesAsistenciaComponent } from './mis-solicitudes';
import { environment } from '@env/environment';

const api = environment.apiBase;
const B = `${api}/me/asistencia/solicitudes`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const sol = (id: number, estado: string) => ({
  id, personaId: 7, fecha: '2026-12-02', tipo: 'CorreccionMarca', horaEntradaPropuesta: '08:00:00', horaSalidaPropuesta: null,
  motivo: 'Olvid\u00e9 marcar', estado, resueltoPor: null, fechaResolucion: null, motivoResolucion: null,
});

describe('MisSolicitudesAsistencia', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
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
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Lista_las_solicitudes_propias', async () => {
    const f = await abrir([sol(1, 'Solicitada'), sol(2, 'Rechazada')]);
    expect(el(f).querySelectorAll('tbody tr').length).toBe(2);
    expect(el(f).textContent).toContain('Correcci\u00f3n de marca');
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

  it('Una_justificacion_no_envia_horas', async () => {
    const f = await abrir([]);
    poner(f, '#tipo', 'JustificacionAusencia');
    f.detectChanges();
    expect(q(f, '#hora-entrada')).toBeNull();
    poner(f, '#fecha', '2026-12-03');
    poner(f, '#motivo', 'Cita m\u00e9dica');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(B);
    expect(r.request.body).toEqual({ tipo: 'JustificacionAusencia', fecha: '2026-12-03', motivo: 'Cita m\u00e9dica' });
    r.flush(sol(4, 'Solicitada'));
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
});
