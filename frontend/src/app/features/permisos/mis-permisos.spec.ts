import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MisPermisosComponent } from './mis-permisos';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const saldos = [
  { tipoPermisoId: 1, nombre: 'Licencia sin goce', codigo: 'LSG', conGoce: false, unidad: 'Dias', tope: 30, consumido: 5, disponible: 25, tieneTope: true },
  { tipoPermisoId: 2, nombre: 'Cita medica', codigo: 'CM', conGoce: true, unidad: 'Horas', tope: null, consumido: 0, disponible: null, tieneTope: false },
];
const sol = (id: number, estado: string) => ({
  id, personaId: 7, tipoPermisoId: 1, fechaDesde: '2026-12-07', fechaHasta: '2026-12-11', fecha: null, horaInicio: null, horaFin: null,
  cantidad: 5, justificacion: null, estado, motivoResolucion: null, fechaCreacion: '2026-11-30T10:00:00Z',
});

describe('MisPermisos', () => {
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
  const saldosReq = () => http.expectOne(r => r.url === `${api}/me/permisos/saldos`);

  async function abrir(solicitudes: object[] = [sol(1, 'Solicitada')]) {
    const f = TestBed.createComponent(MisPermisosComponent);
    await f.whenStable();
    saldosReq().flush(saldos);
    http.expectOne(`${api}/me/permisos/solicitudes`).flush(solicitudes);
    await tick(f);
    f.detectChanges();
    return f;
  }
  async function recargar(f: { whenStable(): Promise<unknown> }) {
    await tick(f);
    saldosReq().flush(saldos);
    http.expectOne(`${api}/me/permisos/solicitudes`).flush([]);
    await tick(f);
  }

  it('Muestra_los_saldos_por_tipo', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('Licencia sin goce');
    expect(el(f).textContent).toContain('25');
  });

  it('Alterna_dias_y_horas_segun_el_tipo_elegido', async () => {
    const f = await abrir();
    poner(f, '#tipo', '1');
    f.detectChanges();
    expect(q(f, '#fecha-desde')).not.toBeNull();
    expect(q(f, '#fecha-hasta')).not.toBeNull();
    expect(q(f, '#hora-inicio')).toBeNull();
    poner(f, '#tipo', '2');
    f.detectChanges();
    expect(q(f, '#fecha-desde')).toBeNull();
    expect(q(f, '#fecha')).not.toBeNull();
    expect(q(f, '#hora-inicio')).not.toBeNull();
    expect(q(f, '#hora-fin')).not.toBeNull();
  });

  it('Solicita_un_tipo_en_dias', async () => {
    const f = await abrir();
    poner(f, '#tipo', '1');
    f.detectChanges();
    await f.whenStable();
    poner(f, '#fecha-desde', '2026-12-14');
    poner(f, '#fecha-hasta', '2026-12-15');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/me/permisos`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ tipoPermisoId: 1, fechaDesde: '2026-12-14', fechaHasta: '2026-12-15' });
    r.flush(sol(2, 'Solicitada'));
    await recargar(f);
  });

  it('Solicita_un_tipo_en_horas', async () => {
    const f = await abrir();
    poner(f, '#tipo', '2');
    f.detectChanges();
    await f.whenStable();
    poner(f, '#fecha', '2026-12-14');
    poner(f, '#hora-inicio', '08:00');
    poner(f, '#hora-fin', '10:00');
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/me/permisos`);
    expect(r.request.body).toEqual({ tipoPermisoId: 2, fecha: '2026-12-14', horaInicio: '08:00', horaFin: '10:00' });
    r.flush(sol(2, 'Solicitada'));
    await recargar(f);
  });

  it('Cancelar_visible_solo_en_Solicitada_y_Aprobada', async () => {
    const f = await abrir([sol(1, 'Solicitada'), sol(2, 'Aprobada'), sol(3, 'Rechazada'), sol(4, 'Cancelada'), sol(5, 'Pendiente')]);
    expect(el(f).querySelectorAll('button[name="cancelar"]').length).toBe(2);
  });

  it('Cancelar_llama_al_API', async () => {
    const f = await abrir([sol(1, 'Aprobada')]);
    q(f, 'button[name="cancelar"]')!.click();
    const r = http.expectOne(`${api}/me/permisos/1/cancelar`);
    expect(r.request.method).toBe('POST');
    r.flush(sol(1, 'Cancelada'));
    await recargar(f);
  });

  it('Avisa_si_el_usuario_no_esta_ligado_a_persona', async () => {
    const f = TestBed.createComponent(MisPermisosComponent);
    await f.whenStable();
    saldosReq().flush({ error: 'x' }, { status: 409, statusText: 'Conflict' });
    http.expectOne(`${api}/me/permisos/solicitudes`).flush({ error: 'x' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('no est\u00e1 ligado a un funcionario');
  });
});
