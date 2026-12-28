import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { MiAsistenciaComponent, accionesDia } from './mi-asistencia';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

describe('MiAsistencia', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const req = () => http.expectOne(r => r.urlWithParams.startsWith(`${api}/me/asistencia?desde=`));
  const dias = [
    { fecha: '2026-12-01', estado: 'Completo', horaEntradaEfectiva: '08:00:00', horaSalidaEfectiva: '17:00:00', minutosTarde: null, minutosSalidaTemprana: null },
    { fecha: '2026-12-02', estado: 'Tardia', horaEntradaEfectiva: '08:25:00', horaSalidaEfectiva: '17:00:00', minutosTarde: 25, minutosSalidaTemprana: null },
    { fecha: '2026-12-03', estado: 'AusenteInjustificado', horaEntradaEfectiva: null, horaSalidaEfectiva: null, minutosTarde: null, minutosSalidaTemprana: null },
  ];

  async function abrir(d: object[] = dias) {
    const f = TestBed.createComponent(MiAsistenciaComponent);
    await f.whenStable();
    req().flush({ dias: d, marcas: [] });
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('Pide_el_mes_actual_completo', async () => {
    const f = TestBed.createComponent(MiAsistenciaComponent);
    await f.whenStable();
    const r = req();
    expect(r.request.urlWithParams.match(/desde=([^&]+)/)![1]).toMatch(/^\d{4}-\d{2}-01$/);
    expect(r.request.urlWithParams.match(/hasta=([^&]+)/)![1]).toMatch(/^\d{4}-\d{2}-(28|29|30|31)$/);
    r.flush({ dias: [], marcas: [] });
    await tick(f);
  });

  it('Renderiza_una_fila_por_dia_con_su_estado', async () => {
    const f = await abrir();
    const filas = el(f).querySelectorAll('tbody tr');
    expect(filas.length).toBe(3);
    expect(filas[1].textContent).toContain('Tard\u00eda');
    expect(filas[1].textContent).toContain('25 min');
    expect(filas[2].textContent).toContain('Ausente injustificado');
  });

  it('Cambiar_de_mes_vuelve_a_consultar', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="anterior"]')!.click();
    await tick(f);
    req().flush({ dias: [], marcas: [] });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('No hay d\u00edas');
  });

  it('Los_dias_por_justificar_llevan_a_mis_solicitudes_con_tipo_y_fecha', async () => {
    const f = await abrir();   // dias de 2026-12: ya cerrados salvo que hoy sea anterior
    const links = [...el(f).querySelectorAll<HTMLAnchorElement>('tbody a')];
    const hrefs = links.map(a => a.getAttribute('href'));
    expect(hrefs).toContain('/mis-solicitudes-asistencia?tipo=JustificacionTardia&fecha=2026-12-02');
    expect(hrefs).toContain('/mis-solicitudes-asistencia?tipo=JustificacionAusencia&fecha=2026-12-03');
    expect(links.length).toBe(2);   // el dia Completo no ofrece nada
  });

  it('accionesDia_cubre_cada_estado_y_respeta_lo_ya_justificado_y_el_dia_en_curso', () => {
    const d = (estado: string, extra: object = {}) => ({ fecha: '2026-12-02', estado, ...extra }) as never;
    const tipos = (x: never, hoy = '2026-12-10') => accionesDia(x, hoy).map(a => a.tipo);
    expect(tipos(d('AusenteInjustificado'))).toEqual(['JustificacionAusencia']);
    expect(tipos(d('MarcaIncompleta'))).toEqual(['CorreccionMarca']);
    expect(tipos(d('Tardia'))).toEqual(['JustificacionTardia']);
    expect(tipos(d('SalidaTemprana'))).toEqual(['JustificacionSalidaTemprana']);
    expect(tipos(d('TardiaYSalidaTemprana'))).toEqual(['JustificacionTardia', 'JustificacionSalidaTemprana']);
    expect(tipos(d('Tardia', { justificado: true }))).toEqual([]);
    expect(tipos(d('AusenteJustificado'))).toEqual([]);
    expect(tipos(d('Completo'))).toEqual([]);
    expect(tipos(d('AusenteInjustificado'), '2026-12-02')).toEqual([]);   // hoy: todavia puede marcar
  });
});
