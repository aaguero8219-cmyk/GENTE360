import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter, Router } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EscalasComponent } from './escalas';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';
import { esperar, jwt, llenar, pulsar } from './planillas.testing';

const url = `${environment.apiBase}/planillas/escalas`;
const urlCats = `${environment.apiBase}/catalogos/categorias-salariales`;
const resumen = { id: 4, numero: 2, estado: 'PorAprobar', fechaAplicacion: '2027-01-01', aplicaSalarioGlobal: false, lineas: 12, creadaPor: 8, enviadaPor: 8 };
const cat = (profesional: boolean) => ({ id: 1, codigoCategoria: 'C1', activo: true, profesional });

describe('Escalas salariales (lista y armado)', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function abrir(permisos: string[], lista: unknown[] = [resumen]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: '7', institucion_id: '1', role: 'th', permisos }));
    const f = TestBed.createComponent(EscalasComponent);
    await f.whenStable();
    http.expectOne(url).flush(lista);
    await esperar(f);
    return { f, el: f.nativeElement as HTMLElement };
  }

  async function abrirForm(f: { whenStable(): Promise<unknown> }, el: HTMLElement, categorias: unknown[] = [cat(true)]) {
    pulsar(el, 'Armar escala');
    http.expectOne(urlCats).flush(categorias);
    await esperar(f);
  }

  it('la_lista_muestra_numero_estado_y_fecha', async () => {
    const { el } = await abrir(['planilla.revisar']);
    const fila = el.querySelector('tbody tr')!.textContent!;
    expect(fila).toContain('2');
    expect(fila).toContain('Por aprobar');
    expect(fila).toContain('01/01/2027');
  });

  it('armar_escala_solo_con_planilla_configurar', async () => {
    expect((await abrir(['planilla.revisar'])).el.textContent).not.toContain('Armar escala');
  });

  it('con_configurar_ofrece_armar', async () => {
    const { el } = await abrir(['planilla.configurar']);
    expect(el.textContent).toContain('Armar escala');
  });

  it('al_armar_envia_salario_global_tipos_y_valores', async () => {
    const { f, el } = await abrir(['planilla.configurar'], []);
    await abrirForm(f, el);
    llenar(el, 'es-fecha', '2027-02-01');
    el.querySelector<HTMLInputElement>('#es-global')!.click();
    llenar(el, 'es-tipo-prof', 'Porcentaje');
    llenar(el, 'es-val-prof', '3,5');
    llenar(el, 'es-tipo-no', 'Monto');
    llenar(el, 'es-val-no', '10000');
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    pulsar(el, 'Armar escala');
    const r = http.expectOne(url);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({
      fechaAplicacion: '2027-02-01', aplicaSalarioGlobal: true, tipoProfesional: 'Porcentaje', valorProfesional: 3.5,
      tipoNoProfesional: 'Monto', valorNoProfesional: 10000, resolucion: null, observacion: null,
    });
    r.flush({ id: 9 });
    await esperar(f);
    expect(navegar).toHaveBeenCalledWith(['/planillas/escalas', 9]);
  });

  it('con_salario_global_y_un_valor_en_cero_muestra_el_error_antes_de_enviar', async () => {
    const { f, el } = await abrir(['planilla.configurar'], []);
    await abrirForm(f, el);
    el.querySelector<HTMLInputElement>('#es-global')!.click();
    llenar(el, 'es-tipo-prof', 'Monto');
    llenar(el, 'es-val-prof', '0');
    pulsar(el, 'Armar escala');
    http.expectNone(url);
    await esperar(f);
    expect(el.textContent).toContain('Con salario global el aumento no puede ser cero.');
  });

  it('avisa_si_los_aumentos_difieren_y_ninguna_categoria_es_profesional', async () => {
    const { f, el } = await abrir(['planilla.configurar'], []);
    await abrirForm(f, el, [cat(false)]);
    llenar(el, 'es-tipo-prof', 'Porcentaje');
    llenar(el, 'es-val-prof', '5');
    llenar(el, 'es-tipo-no', 'Porcentaje');
    llenar(el, 'es-val-no', '3');
    await esperar(f);
    expect(el.textContent).toContain('Ninguna categor\u00eda est\u00e1 marcada como profesional');
  });

  it('no_avisa_si_hay_profesionales_o_los_aumentos_son_iguales', async () => {
    const a = await abrir(['planilla.configurar'], []);
    await abrirForm(a.f, a.el, [cat(true)]);
    llenar(a.el, 'es-val-prof', '5');
    await esperar(a.f);
    expect(a.el.textContent).not.toContain('marcada como profesional');
  });
});
