import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DEBOUNCE_PREVIEW_MS, SolicitarHorasExtraComponent } from './solicitar';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

function escribir(f: { nativeElement: unknown }, sel: string, valor: string) {
  const c = el(f).querySelector<HTMLInputElement | HTMLTextAreaElement>(sel)!;
  c.value = valor;
  c.dispatchEvent(new Event('input'));
}

describe('SolicitarHorasExtra', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function conPersona() {
    const f = TestBed.createComponent(SolicitarHorasExtraComponent);
    await f.whenStable();
    escribir(f, '#he-buscar', 'ana');
    await f.whenStable();
    el(f).querySelector<HTMLButtonElement>('button[name="buscar"]')!.click();
    http.expectOne(r => r.url.startsWith(`${api}/personas`))
      .flush({ items: [{ id: 5, nombre: 'Ana', primerApellido: 'Mora', numeroIdentificacion: 'x' }], total: 1, pagina: 1, tamano: 10 });
    await tick(f);
    f.detectChanges();
    el(f).querySelector<HTMLButtonElement>('button[name="elegir"]')!.click();
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('muestra_en_vivo_tipo_estimado_y_total_al_pie', async () => {
    const f = await conPersona();
    escribir(f, '#he-fecha-0', '2026-12-20'); // domingo
    escribir(f, '#he-horas-0', '2');
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('.tipo-estimado')!.textContent).toContain('Feriado/Descanso');
    el(f).querySelector<HTMLButtonElement>('button[name="agregar-linea"]')!.click();
    await tick(f);
    f.detectChanges();
    escribir(f, '#he-fecha-1', '2026-12-21'); // lunes
    escribir(f, '#he-horas-1', '1.5');
    await tick(f);
    f.detectChanges();
    const tipos = el(f).querySelectorAll('.tipo-estimado');
    expect(tipos[1].textContent).toContain('Ordinaria');
    expect(el(f).querySelector('.total-horas')!.textContent!.trim()).toBe('3.5');
  });

  it('envia_lineas_y_muestra_el_resultado_del_backend_con_aviso_de_tope', async () => {
    const f = await conPersona();
    escribir(f, '#he-just', 'Cierre de periodo');
    escribir(f, '#he-fecha-0', '2026-12-21');
    escribir(f, '#he-horas-0', '3');
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/horas-extra`);
    expect(post.request.body).toEqual({ personaId: 5, justificacion: 'Cierre de periodo', lineas: [{ fecha: '2026-12-21', horas: 3 }] });
    post.flush({
      solicitud: { id: 9, totalHoras: 3, costoEstimadoTotal: 12345.5 },
      lineas: [{ id: 1, fecha: '2026-12-21', horas: 3, tipo: 'Ordinaria', factorAplicado: 1.5, costoEstimado: 12345.5, excedeTope: true }],
      cadena: [],
    });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Solicitud 9 creada');
    expect(el(f).textContent).toContain('Excede el tope diario');
    expect(el(f).textContent).toContain('12,345.50');
  });

  it('no_envia_si_faltan_datos_y_lista_los_faltantes', async () => {
    const f = TestBed.createComponent(SolicitarHorasExtraComponent);
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    f.detectChanges();
    http.expectNone(`${api}/horas-extra`);
    expect(el(f).textContent).toContain('Seleccione el funcionario.');
    expect(el(f).textContent).toContain('La justificación es obligatoria.');
  });

  const esperarPreview = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r, DEBOUNCE_PREVIEW_MS + 100)); await f.whenStable(); };

  it('en_vivo_pide_estimar_con_debounce_y_muestra_tipo_real_costo_y_aviso_de_tope', async () => {
    const f = await conPersona();
    escribir(f, '#he-fecha-0', '2026-12-21'); // lunes: el guess diria Ordinaria
    escribir(f, '#he-horas-0', '6');
    await f.whenStable();
    http.expectNone(`${api}/horas-extra/estimar`); // aun dentro del debounce
    await esperarPreview(f);
    const r = http.expectOne(`${api}/horas-extra/estimar`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ personaId: 5, lineas: [{ fecha: '2026-12-21', horas: 6 }] });
    r.flush({
      sinSalarioBase: false, totalHoras: 6, costoEstimadoTotal: 36000,
      lineas: [{ fecha: '2026-12-21', horas: 6, tipo: 'FeriadoDescanso', factorAplicado: 2, costoEstimado: 36000, excedeTope: true }],
    });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('.tipo-estimado')!.textContent).toContain('Feriado/Descanso'); // tipo real del backend (feriado)
    expect(el(f).querySelector('.tipo-estimado')!.textContent).not.toContain('(estimado)');
    expect(el(f).querySelector('.costo-estimado')!.textContent).toContain('36,000.00');
    expect(el(f).querySelector('.tope-estimado')!.textContent).toContain('Excede el tope diario');
    expect(el(f).querySelector('.aviso-tope-global')).not.toBeNull();
    expect(el(f).querySelector('.total-costo')!.textContent).toContain('36,000.00');
  });

  it('en_vivo_sin_salario_base_lo_muestra_en_vez_de_costos', async () => {
    const f = await conPersona();
    escribir(f, '#he-fecha-0', '2026-12-21');
    escribir(f, '#he-horas-0', '2');
    await esperarPreview(f);
    http.expectOne(`${api}/horas-extra/estimar`).flush({ sinSalarioBase: true, lineas: [], totalHoras: 2, costoEstimadoTotal: 0 });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('.sin-salario')).not.toBeNull();
    expect(el(f).querySelector('.costo-estimado')!.textContent).not.toContain('0.00');
  });
});
