import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ConceptosComponent } from './conceptos';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/conceptos`;
const EFECTOS = ['cotiza', 'gravaRenta', 'sumaAguinaldo', 'sumaSalarioEscolar', 'permiteSalarioGlobal'];

describe('Conceptos de rebajo', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function formulario() {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos: ['planilla.ver', 'planilla.configurar'] }));
    const f = TestBed.createComponent(ConceptosComponent);
    await f.whenStable();
    http.expectOne(url).flush([]);
    await esperar(f);
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Nuevo concepto');
    await esperar(f);
    llenar(el, 'co-codigo', 'PENSION_ALIM');
    llenar(el, 'co-nombre', 'Pension alimentaria');
    llenar(el, 'co-tipo', 'MontoMensual');
    llenar(el, 'co-orden', '5');
    llenar(el, 'co-norma', 'Codigo de Familia');
    llenar(el, 'co-desde', '2026-01-01');
    for (const e of EFECTOS) el.querySelector<HTMLInputElement>(`#co-${e}-no`)!.click();
    return { f, el };
  }

  it('la_clase_solo_se_ofrece_con_naturaleza_rebajo_y_se_exige', async () => {
    const { f, el } = await formulario();
    llenar(el, 'co-naturaleza', 'Pago');
    await esperar(f);
    expect(el.querySelector('#co-clase')).toBeNull();
    llenar(el, 'co-naturaleza', 'Rebajo');
    await esperar(f);
    expect(el.querySelector('#co-clase')).not.toBeNull();
    pulsar(el, 'Proponer concepto');
    await esperar(f);
    http.expectNone(url);
    expect(el.querySelector('#co-clase-err')?.textContent).toContain('clase');
  });

  it('el_rebajo_se_envia_con_su_clase', async () => {
    const { f, el } = await formulario();
    llenar(el, 'co-naturaleza', 'Rebajo');
    await esperar(f);
    llenar(el, 'co-clase', 'PensionAlimentaria');
    pulsar(el, 'Proponer concepto');
    const r = http.expectOne(url);
    expect(r.request.body.claseRebajo).toBe('PensionAlimentaria');
    expect(r.request.body.naturaleza).toBe('Rebajo');
    r.flush({});
    await esperar(f);
    http.expectOne(url).flush([]);
  });
});
