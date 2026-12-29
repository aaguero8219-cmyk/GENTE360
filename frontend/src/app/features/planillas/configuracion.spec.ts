import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ConfiguracionPlanillaComponent } from './configuracion';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/configuracion`;

const conf = { tipoInstitucion: 'Municipalidad', aguinaldoMesInicio: 12, aguinaldoValidado: false, frecuenciaPago: null as string | null, redondeoDecimales: 2,
  adelantoQuincenal: false, responsableCreditosId: null as number | null, responsableCreditos: null as string | null };
const pend = [
  { codigo: 'frecuencia_pago', mensaje: 'Defina la frecuencia de pago.', referencia: null },
  { codigo: 'parametro_nacional', mensaje: 'El par\u00e1metro nacional CCSS_IVM_OBRERO no est\u00e1 aprobado para 2026.', referencia: 'CCSS_IVM_OBRERO' },
];

describe('Configuracion de planilla', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(c: typeof conf = conf) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos: ['planilla.ver', 'planilla.configurar'] }));
    const f = TestBed.createComponent(ConfiguracionPlanillaComponent);
    await f.whenStable();
    http.expectOne(url).flush(c);
    http.expectOne(`${url}/pendientes`).flush(pend);
    http.expectOne(`${url}/revisores`).flush([{ id: 9, nombre: 'Rosa Solano' }]);
    await esperar(f);
    return f;
  }

  it('muestra_la_configuracion_y_los_pendientes', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector<HTMLSelectElement>('#cf-tipo')!.value).toBe('Municipalidad');
    expect(el.textContent).toContain('Defina la frecuencia de pago.');
    expect(el.textContent).toContain('CCSS_IVM_OBRERO');
    expect(el.textContent).toContain('Sin validar');
  });

  it('guardar_envia_solo_lo_que_cambio', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'cf-frecuencia', 'Quincenal');
    pulsar(el, 'Guardar configuraci');
    const r = http.expectOne(url);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ frecuenciaPago: 'Quincenal' });
    r.flush({ ...conf, frecuenciaPago: 'Quincenal' });
    await esperar(f);
    http.expectOne(`${url}/pendientes`).flush([pend[1]]);
    await esperar(f);
    expect(el.textContent).not.toContain('Defina la frecuencia de pago.');
  });

  it('validar_el_periodo_propuesto_envia_el_mes', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Validar periodo');
    const r = http.expectOne(url);
    expect(r.request.body).toEqual({ aguinaldoMesInicio: 12 });
    r.flush({ ...conf, aguinaldoValidado: true });
    await esperar(f);
    http.expectOne(`${url}/pendientes`).flush([]);
    await esperar(f);
    expect(el.textContent).toContain('Validado');
  });

  it('una_respuesta_409_muestra_el_motivo_y_conserva_lo_elegido', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    llenar(el, 'cf-frecuencia', 'Mensual');
    pulsar(el, 'Guardar configuraci');
    http.expectOne(url).flush({ mensaje: 'Otra persona actualiz\u00f3 la configuraci\u00f3n al mismo tiempo; vuelva a intentarlo.' },
      { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Otra persona actualiz');
    expect(el.querySelector<HTMLSelectElement>('#cf-frecuencia')!.value).toBe('Mensual');
  });

  it('adelanto_solo_se_ofrece_en_mensual_y_se_designa_a_la_responsable', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('#cf-adelanto')).toBeNull();
    llenar(el, 'cf-frecuencia', 'Mensual');
    await esperar(f);
    llenar(el, 'cf-adelanto', 'si');
    llenar(el, 'cf-responsable', '9');
    pulsar(el, 'Guardar configuraci');
    const r = http.expectOne(url);
    expect(r.request.body).toEqual({ frecuenciaPago: 'Mensual', adelantoQuincenal: true, responsableCreditosId: 9 });
    r.flush({ ...conf, frecuenciaPago: 'Mensual', adelantoQuincenal: true, responsableCreditosId: 9, responsableCreditos: 'Rosa Solano' });
    await esperar(f);
    http.expectOne(`${url}/pendientes`).flush([]);
    await esperar(f);
    expect(el.querySelector<HTMLSelectElement>('#cf-adelanto')!.value).toBe('si');
  });

  it('avisa_si_la_responsable_ya_no_puede_revisar', async () => {
    const f = await abrir({ ...conf, responsableCreditosId: 4, responsableCreditos: 'Marta Vega' });
    expect((f.nativeElement as HTMLElement).querySelector('#cf-responsable')!.textContent).toContain('Marta Vega (ya no puede revisar)');
  });
});
