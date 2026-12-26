import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ParametrosComponent } from './parametros';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { botones, esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/parametros`;

const base = {
  vigenteDesde: '2026-01-01', vigenteHasta: null, norma: 'Acuerdo de Junta', propuestoEn: '2026-01-01T00:00:00Z',
  resueltoPor: null, resueltoEn: null, requiereRevision: false,
};
const propia = { ...base, id: 1, codigo: 'ASOC_SOLIDARISTA', tipo: 'Tasa', valor: { tasa: '0.05' }, estado: 'Propuesto', propuestoPor: 7 };
const ajena = { ...base, id: 2, codigo: 'POLIZA_RT', tipo: 'Monto', valor: { monto: '1720.00' }, estado: 'Propuesto', propuestoPor: 8 };
const revisar = { ...base, id: 3, codigo: 'CCSS_SEM_OBRERO', tipo: 'Tasa', valor: { tasa: '0.0550' }, estado: 'Aprobado', propuestoPor: 8, requiereRevision: true };

const todo = ['planilla.ver', 'planilla.configurar', 'planilla.revisar'];

describe('Parametros de planilla de la institucion', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(permisos = todo, lista: unknown[] = [propia, ajena, revisar]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(ParametrosComponent);
    await f.whenStable();
    http.expectOne(url).flush(lista);
    await esperar(f);
    return f;
  }

  it('el_boton_de_aprobar_no_aparece_en_una_propuesta_propia', async () => {
    const f = await abrir();
    const etiquetas = botones(f.nativeElement).map((b) => b.getAttribute('aria-label') ?? '');
    expect(etiquetas).toContain('Aprobar POLIZA_RT');
    expect(etiquetas).not.toContain('Aprobar ASOC_SOLIDARISTA');
  });

  it('sin_planilla_revisar_no_se_ofrece_aprobar', async () => {
    const f = await abrir(['planilla.ver', 'planilla.configurar']);
    const etiquetas = botones(f.nativeElement).map((b) => b.getAttribute('aria-label') ?? '');
    expect(etiquetas).not.toContain('Aprobar POLIZA_RT');
  });

  it('sin_planilla_configurar_no_hay_formulario_de_propuesta', async () => {
    const f = await abrir(['planilla.ver']);
    expect((f.nativeElement as HTMLElement).querySelector('#pp-codigo')).toBeNull();
  });

  it('muestra_tasas_en_porcentaje_montos_origen_y_revision_en_texto', async () => {
    const f = await abrir();
    const t = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(t).toContain('5 %');
    expect(t).toContain('5.5 %');
    expect(t).toContain('1720.00');
    expect(t).toContain('Instituci\u00f3n');
    expect(t).toContain('Requiere revisi\u00f3n');
  });

  it('un_monto_se_envia_como_texto_exacto', async () => {
    const f = await abrir(todo, []);
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'pp-codigo', 'POLIZA_RT');
    llenar(el, 'pp-tipo', 'Monto');
    await esperar(f);
    llenar(el, 'pp-monto', '1720.50');
    llenar(el, 'pp-desde', '2026-02-01');
    llenar(el, 'pp-norma', 'Contrato INS');
    pulsar(el, 'Proponer');
    const r = http.expectOne(url);
    expect(r.request.body.valor).toEqual({ monto: '1720.50' });
    r.flush({ ...ajena });
    await esperar(f);
    http.expectOne(url).flush([]);
    await esperar(f);
  });

  it('una_respuesta_409_al_aprobar_muestra_el_motivo', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    botones(el).find((b) => b.getAttribute('aria-label') === 'Aprobar POLIZA_RT')!.click();
    http.expectOne(`${url}/2/aprobar`).flush({ mensaje: 'La propuesta ya fue resuelta.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('La propuesta ya fue resuelta.');
  });
});
