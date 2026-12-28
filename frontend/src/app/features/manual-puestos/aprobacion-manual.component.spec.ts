import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AprobacionManualComponent } from './aprobacion-manual.component';
import { StepUpService } from '@shared/step-up/step-up.service';
import { Autorizacion } from '@core/auth/autorizacion';
import { environment } from '@env/environment';

const api = environment.apiBase;
const base = `${api}/manual-puestos/aprobacion`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };
const filas = {
  items: [
    { id: 11, clasePuestoId: 7, codigoClase: 'PROF2', nombreCargo: 'Profesional 2', version: 3, consecutivo: 'PROF2-v3', estado: 'Pendiente', fechaCreacion: '2026-12-20T00:00:00Z' },
    { id: 12, clasePuestoId: 8, codigoClase: 'TEC1', nombreCargo: 'T\u00e9cnico 1', version: 1, consecutivo: 'TEC1-v1', estado: 'EnFirma', fechaCreacion: '2026-12-21T00:00:00Z' },
  ],
  total: 2,
};

describe('AprobacionManual', () => {
  let http: HttpTestingController;
  let abrirVentana: ReturnType<typeof vi.spyOn>;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Autorizacion, useValue: { tienePermiso: () => true } }],
    });
    http = TestBed.inject(HttpTestingController);
    abrirVentana = vi.spyOn(window, 'open').mockReturnValue({ opener: null } as unknown as Window);
  });
  afterEach(() => { http.verify(); vi.restoreAllMocks(); });

  async function abrir() {
    const f = TestBed.createComponent(AprobacionManualComponent);
    await f.whenStable();
    http.expectOne(base).flush(filas);
    await tick(f);
    return f;
  }
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const btn = (f: { nativeElement: unknown }, name: string) => el(f).querySelector<HTMLButtonElement>(`button[name="${name}"]`)!;
  function escribir(f: { nativeElement: unknown }, id: string, valor: string) {
    const c = el(f).querySelector<HTMLTextAreaElement>('#' + id)!;
    c.value = valor; c.dispatchEvent(new Event('input'));
  }

  it('la_bandeja_lista_los_pendientes', async () => {
    const f = await abrir();
    const t = el(f).textContent!;
    expect(t).toContain('PROF2-v3'); expect(t).toContain('Profesional 2'); expect(t).toContain('Pendiente');
    expect(t).toContain('TEC1-v1'); expect(t).toContain('EnFirma');
    // EnFirma ya no se resuelve por clic: sin acciones
    expect(el(f).querySelectorAll('button[name="aprobar"]').length).toBe(1);
  });

  it('aprobar_por_clave_manda_los_headers_step_up', async () => {
    const f = await abrir();
    vi.spyOn(TestBed.inject(StepUpService), 'pedir').mockResolvedValue({ metodo: 'clave', codigo: 'secreta' });
    btn(f, 'aprobar').click(); await tick(f);
    btn(f, 'firmar-clave').click(); await tick(f);
    const r = http.expectOne(`${base}/11/aprobar`);
    expect(r.request.headers.get('X-StepUp-Metodo')).toBe('clave');
    expect(r.request.headers.get('X-StepUp-Codigo')).toBe('secreta');
    expect(r.request.body).toEqual({ metodo: 'stepup' });
    r.flush({ id: 11, estado: 'Vigente' });
    await tick(f);
    http.expectOne(base).flush({ items: [], total: 0 });
  });

  it('aprobar_por_firma_digital_manda_metodo_firma_y_redirige_a_urlFirma', async () => {
    const f = await abrir();
    btn(f, 'aprobar').click(); await tick(f);
    btn(f, 'firmar-digital').click(); await tick(f);
    const r = http.expectOne(`${base}/11/aprobar`);
    expect(r.request.body).toEqual({ metodo: 'firma' });
    expect(r.request.headers.has('X-StepUp-Metodo')).toBe(false);
    r.flush({ id: 11, estado: 'EnFirma', urlFirma: 'https://rubrica.test/firmar/ABC' });
    await tick(f);
    expect(abrirVentana).toHaveBeenCalledWith('https://rubrica.test/firmar/ABC', '_blank');
    http.expectOne(base).flush(filas);
  });

  it('firma_digital_no_habilitada_400_oculta_la_opcion', async () => {
    const f = await abrir();
    btn(f, 'aprobar').click(); await tick(f);
    btn(f, 'firmar-digital').click(); await tick(f);
    http.expectOne(`${base}/11/aprobar`).flush({ errors: { metodo: ['La firma digital no est\u00e1 habilitada para esta instituci\u00f3n.'] } }, { status: 400, statusText: 'Bad Request' });
    await tick(f);
    expect(btn(f, 'firmar-digital')).toBeNull();
    expect(btn(f, 'firmar-clave')).not.toBeNull();
  });

  it('409_con_urlFirma_redirige_a_la_firma', async () => {
    const f = await abrir();
    btn(f, 'aprobar').click(); await tick(f);
    btn(f, 'firmar-digital').click(); await tick(f);
    http.expectOne(`${base}/11/aprobar`).flush({ error: 'EnFirma', urlFirma: 'https://rubrica.test/firmar/XYZ' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    expect(abrirVentana).toHaveBeenCalledWith('https://rubrica.test/firmar/XYZ', '_blank');
    http.expectOne(base).flush(filas);
  });

  for (const [accion, boton] of [['rechazar', 'rechazar'], ['devolver', 'devolver']] as const) {
    it(`${accion}_exige_justificacion_y_no_envia_si_esta_vacia`, async () => {
      const f = await abrir();
      btn(f, boton).click(); await tick(f);
      el(f).querySelector<HTMLButtonElement>('button[type="submit"]')!.click(); await tick(f);
      http.expectNone(`${base}/11/${accion}`);
      expect(el(f).textContent).toContain('obligatorio');
    });

    it(`${accion}_envia_la_justificacion`, async () => {
      const f = await abrir();
      btn(f, boton).click(); await tick(f);
      escribir(f, 'motivo', 'Falta detalle en competencias');
      el(f).querySelector<HTMLButtonElement>('button[type="submit"]')!.click(); await tick(f);
      const r = http.expectOne(`${base}/11/${accion}`);
      expect(r.request.body).toEqual({ justificacion: 'Falta detalle en competencias' });
      r.flush({ id: 11, estado: 'x' });
      await tick(f);
      http.expectOne(base).flush({ items: [], total: 0 });
    });
  }

  it('sin_permiso_no_muestra_acciones', async () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Autorizacion, useValue: { tienePermiso: () => false } }] });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(AprobacionManualComponent);
    await f.whenStable();
    http.expectOne(base).flush(filas);
    await tick(f);
    expect(el(f).querySelectorAll('button[name="aprobar"]').length).toBe(0);
  });
});
