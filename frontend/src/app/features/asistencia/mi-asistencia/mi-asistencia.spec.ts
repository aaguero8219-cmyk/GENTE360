import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MiAsistenciaComponent } from './mi-asistencia';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

describe('MiAsistencia', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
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
});
