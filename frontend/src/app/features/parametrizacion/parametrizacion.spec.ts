import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ParametrizacionComponent } from './parametrizacion';
import { TemaService } from '@core/tema/tema.service';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/parametrizacion`;

describe('Parametrizacion de la institucion', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); document.body.removeAttribute('style'); });

  async function abrir(modulos: string[] = ['expediente', 'personas']) {
    const f = TestBed.createComponent(ParametrizacionComponent);
    await f.whenStable();
    http.expectOne(`${base}/terminologia`).flush({ persona: 'Funcionario', unidad: 'Departamento' });
    http.expectOne(`${base}/marca`).flush({ colorPrimario: '#1D2958', colorSecundario: '#C9A84C' });
    http.expectOne(`${base}/modulos`).flush(modulos);
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    return f;
  }

  function escribir(el: HTMLElement, id: string, v: string) {
    const i = el.querySelector<HTMLInputElement>('#' + id)!;
    i.value = v;
    i.dispatchEvent(new Event('input'));
  }

  function pulsar(el: HTMLElement, texto: string) {
    [...el.querySelectorAll('button')].find((b) => b.textContent?.includes(texto))!.click();
  }

  it('Guarda_terminologia_y_marca', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;

    escribir(el, 'term-persona', 'Colaborador');
    pulsar(el, 'Guardar terminolog');
    const t = http.expectOne(`${base}/terminologia`);
    expect(t.request.method).toBe('PUT');
    expect(t.request.body).toEqual({ persona: 'Colaborador', unidad: 'Departamento' });
    t.flush(t.request.body);
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    expect(el.textContent).toContain('Terminolog\u00eda guardada');

    [...el.querySelectorAll<HTMLElement>('[role="tab"]')].find((b) => b.textContent?.includes('Marca'))!.click();
    await f.whenStable();
    escribir(el, 'color-primario', '#0B4B35');
    escribir(el, 'color-secundario', '#12A86B');
    pulsar(el, 'Guardar marca');
    const m = http.expectOne(`${base}/marca`);
    expect(m.request.method).toBe('PUT');
    expect(m.request.body).toEqual({ colorPrimario: '#0B4B35', colorSecundario: '#12A86B' });
    m.flush(m.request.body);
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    expect(TestBed.inject(TemaService).colores()).toEqual({ primario: '#0B4B35', secundario: '#12A86B' });
    expect(document.body.style.getPropertyValue('--is-azul')).toBe('#0B4B35');
  });

  it('Rechaza_color_invalido_sin_llamar_al_api', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    [...el.querySelectorAll<HTMLElement>('[role="tab"]')].find((b) => b.textContent?.includes('Marca'))!.click();
    await f.whenStable();
    escribir(el, 'color-primario', 'rojo');
    pulsar(el, 'Guardar marca');
    http.expectNone(`${base}/marca`);
    await f.whenStable();
    expect(el.textContent).toContain('#RRGGBB');
  });

  it('Guarda_modulos_activados', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    [...el.querySelectorAll<HTMLElement>('[role="tab"]')].find((b) => b.textContent?.includes('M\u00f3dulos'))!.click();
    await f.whenStable();
    el.querySelector<HTMLInputElement>('#mod-vacaciones')!.click();
    pulsar(el, 'Guardar m');
    const r = http.expectOne(`${base}/modulos`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual(['expediente', 'personas', 'vacaciones']);
    r.flush(r.request.body);
  });

  it('Muestra_el_error_del_api_al_guardar', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    pulsar(el, 'Guardar terminolog');
    http.expectOne(`${base}/terminologia`).flush({ errors: { terminologia: ['Debe ser un objeto JSON.'] } }, { status: 400, statusText: 'Bad Request' });
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    expect(el.textContent).toContain('Debe ser un objeto JSON.');
  });

  async function pestanaModulos(f: { whenStable(): Promise<unknown> }, el: HTMLElement) {
    [...el.querySelectorAll<HTMLElement>('[role="tab"]')].find((b) => b.textContent?.includes('M\u00f3dulos'))!.click();
    await f.whenStable();
  }

  it('Planillas_aparece_en_solo_lectura_con_la_nota_de_la_plataforma', async () => {
    const f = await abrir(['expediente', 'personas', 'planillas']);
    const el = f.nativeElement as HTMLElement;
    await pestanaModulos(f, el);
    const chk = el.querySelector<HTMLInputElement>('#mod-planillas')!;
    expect(chk.checked).toBe(true);
    expect(chk.disabled).toBe(true);
    expect(el.textContent).toContain('Lo activa la administraci\u00f3n de la plataforma');
    expect(el.textContent).toContain('Activo');
  });

  it('Guardar_modulos_conserva_planillas_activo', async () => {
    const f = await abrir(['expediente', 'personas', 'planillas']);
    const el = f.nativeElement as HTMLElement;
    await pestanaModulos(f, el);
    el.querySelector<HTMLInputElement>('#mod-vacaciones')!.click();
    pulsar(el, 'Guardar m');
    const r = http.expectOne(`${base}/modulos`);
    expect(r.request.body).toEqual(['expediente', 'personas', 'planillas', 'vacaciones']);
    r.flush(r.request.body);
  });

  it('Guardar_modulos_conserva_planillas_inactivo', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    await pestanaModulos(f, el);
    expect(el.querySelector<HTMLInputElement>('#mod-planillas')!.checked).toBe(false);
    pulsar(el, 'Guardar m');
    const r = http.expectOne(`${base}/modulos`);
    expect(r.request.body).not.toContain('planillas');
    r.flush(r.request.body);
  });
});
