import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { NombramientoFormComponent } from './nombramiento-form';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

function poner(el: HTMLElement, id: string, v: string) {
  const i = el.querySelector<HTMLInputElement | HTMLSelectElement>('#' + id)!;
  i.value = v;
  i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input'));
}
const enviar = (el: HTMLElement) => el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

const vacante = {
  id: 12, numero: 'P-0012', clase: 'Profesional 2', jornada: 'Tiempo completo', unidadId: 3, condicion: 'Propiedad',
  categoriaSalarial: null, montoBase: null, partida: null, estado: 'Activa', ocupante: null,
};

describe('NombramientoForm con plaza', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir() {
    const f = TestBed.createComponent(NombramientoFormComponent);
    f.componentRef.setInput('personaId', 7);
    await f.whenStable();
    http.expectOne(`${api}/nombramientos/jornadas`).flush([]);
    const r = http.expectOne(x => x.url.startsWith(`${api}/plazas`));
    expect(r.request.url).toContain('estado=Activa');
    expect(r.request.url).toContain('ocupacion=vacante');
    r.flush({ items: [vacante], total: 1 });
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('al elegir una plaza prellena clase, jornada y unidad y envia PlazaId', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    poner(el, 'plaza', '12');
    http.expectOne(`${api}/plazas/12`).flush({ plaza: { id: 12 }, ocupante: null, movimientos: [] });
    await tick(f);
    f.detectChanges();
    expect(el.querySelector<HTMLInputElement>('#clase')!.value).toBe('Profesional 2');
    expect(el.querySelector<HTMLInputElement>('#jornada')!.value).toBe('Tiempo completo');
    expect(el.querySelector<HTMLInputElement>('#unidad')!.value).toBe('3');
    poner(el, 'puesto', 'Analista');
    poner(el, 'condicion', 'Interino');
    await f.whenStable();
    enviar(el);
    const r = http.expectOne(`${api}/personas/7/nombramientos`);
    expect(r.request.body).toEqual({
      puesto: 'Analista', clase: 'Profesional 2', jornada: 'Tiempo completo', condicion: 'Interino', unidadId: 3, plazaId: 12,
    });
    r.flush({ id: 1 }, { status: 201, statusText: 'Created' });
    await tick(f);
  });

  it('al elegir una plaza clasificada muestra clase, especialidad, categoria y presupuesto; sin clasificar no muestra filas', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    poner(el, 'plaza', '12');
    http.expectOne(`${api}/plazas/12`).flush({
      plaza: { id: 12, claseDePuestoId: 1, especialidadId: 2, categoriaSalarialId: 3, programa: '01', fuenteFinanciamiento: '001' },
      ocupante: null, movimientos: [],
    });
    await tick(f);
    http.expectOne(`${api}/catalogos/clases-puesto`).flush([{ id: 1, codigo: 'PROF2', nombre: 'Profesional 2', activo: true }]);
    http.expectOne(`${api}/catalogos/especialidades`).flush([{ id: 2, codigo: 'ADM', nombre: 'Administracion', activo: true }]);
    http.expectOne(`${api}/catalogos/categorias-salariales`).flush([{ id: 3, codigoCategoria: 'C-12', activo: true }]);
    await tick(f);
    f.detectChanges();
    const sec = el.querySelector('[data-seccion="clasificacion"]')?.textContent ?? '';
    expect(sec).toContain('PROF2');
    expect(sec).toContain('Profesional 2');
    expect(sec).toContain('Administracion');
    expect(sec).toContain('C-12');
    expect(sec).toContain('001');

    poner(el, 'plaza', '');
    await tick(f);
    f.detectChanges();
    expect(el.querySelector('[data-seccion="clasificacion"]')).toBeNull();
  });

  it('sin plaza no llama a la API y avisa', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    poner(el, 'puesto', 'Analista');
    poner(el, 'clase', 'X');
    poner(el, 'jornada', 'Y');
    poner(el, 'condicion', 'Propiedad');
    await f.whenStable();
    enviar(el);
    await tick(f);
    f.detectChanges();
    expect(el.textContent).toContain('Seleccione la plaza');
  });

  it('nombramiento solapado muestra el mensaje 409', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    poner(el, 'plaza', '12');
    http.expectOne(`${api}/plazas/12`).flush({ plaza: { id: 12 }, ocupante: null, movimientos: [] });
    await tick(f);
    f.detectChanges();
    poner(el, 'puesto', 'Profesional 2');
    poner(el, 'condicion', 'Propiedad');
    await f.whenStable();
    enviar(el);
    http.expectOne(`${api}/personas/7/nombramientos`)
      .flush({ error: 'El nombramiento se traslapa con otro nombramiento de la persona.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el.textContent).toContain('se traslapa');
  });
});
