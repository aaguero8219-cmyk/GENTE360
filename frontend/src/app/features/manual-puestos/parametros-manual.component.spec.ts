import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ParametrosManualComponent } from './parametros-manual.component';
import { Autorizacion } from '@core/auth/autorizacion';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };
const personas = { items: [
  { id: 5, tipoIdentificacion: 'cedula', numeroIdentificacion: '1-0555-0555', nombre: 'Mar\u00eda', primerApellido: 'Rojas', segundoApellido: 'Soto', unidadId: 2, estado: 'Activo', fechaIngreso: '2020-01-01', fechaBaseAntiguedad: '2020-01-01' },
  { id: 6, tipoIdentificacion: 'cedula', numeroIdentificacion: '2-0666-0666', nombre: 'Jos\u00e9', primerApellido: 'Vega', unidadId: 2, estado: 'Activo', fechaIngreso: '2020-01-01', fechaBaseAntiguedad: '2020-01-01' },
], total: 2, pagina: 1, tamano: 50 };
const unidades = [{ id: 2, codigo: 'TH', nombre: 'Talento Humano', padreId: null, jefaturaPersonaId: null, activo: true }];

describe('ParametrosManual', () => {
  let http: HttpTestingController;
  const montar = (puede: boolean) => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Autorizacion, useValue: { tienePermiso: (p: string) => puede && p === 'manual-puestos.gestionar' } }],
    });
    http = TestBed.inject(HttpTestingController);
  };
  afterEach(() => http.verify());

  async function abrir(puede: boolean, actual: number | null = null) {
    montar(puede);
    const f = TestBed.createComponent(ParametrosManualComponent);
    await f.whenStable();
    http.expectOne(`${api}/manual-puestos/parametros`).flush({ personaAprobadoraId: actual });
    await tick(f);
    if (actual) http.expectOne(`${api}/personas/${actual}`).flush(personas.items[0]);
    await tick(f);
    return f;
  }
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

  it('carga_el_aprobador_actual', async () => {
    const f = await abrir(true, 5);
    expect(el(f).textContent).toContain('Mar\u00eda Rojas Soto');
  });

  it('el_modal_lista_colaboradores_con_4_columnas_y_guarda_el_seleccionado', async () => {
    const f = await abrir(true);
    el(f).querySelector<HTMLButtonElement>('button[name="seleccionar-aprobador"]')!.click();
    http.expectOne((r) => r.url.startsWith(`${api}/personas?`) && r.url.includes('estado=Activo')).flush(personas);
    http.expectOne(`${api}/catalogos/unidades`).flush(unidades);
    await tick(f);
    const ths = [...el(f).querySelectorAll('th')].map((t) => t.textContent!.trim());
    expect(ths).toEqual(expect.arrayContaining(['ID', 'Nombre completo', 'Puesto', 'Unidad']));
    expect(el(f).textContent).toContain('Talento Humano');
    el(f).querySelector<HTMLInputElement>('input[name="aprobador"][value="6"]')!.click();
    await tick(f);
    el(f).querySelector<HTMLButtonElement>('button[name="guardar"]')!.click();
    const r = http.expectOne(`${api}/manual-puestos/parametros`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ personaAprobadoraId: 6 });
    r.flush({ personaAprobadoraId: 6 });
    await tick(f);
    expect(el(f).textContent).toContain('El aprobador del Manual de Puestos ha sido asignado correctamente.');
  });

  it('sin_permiso_gestionar_no_hay_boton_de_seleccion', async () => {
    const f = await abrir(false);
    expect(el(f).querySelector('button[name="seleccionar-aprobador"]')).toBeNull();
    expect(el(f).querySelector('button[name="guardar"]')).toBeNull();
  });
});
