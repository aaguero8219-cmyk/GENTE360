import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { PersonaFormComponent } from './persona-form';
import { environment } from '@env/environment';

describe('Alta de persona', () => {
  let http: HttpTestingController;
  let nav: ReturnType<typeof vi.spyOn>;
  const url = `${environment.apiBase}/personas`;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    nav = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  });
  afterEach(() => http.verify());

  function poner(el: HTMLElement, id: string, v: string) {
    const i = el.querySelector<HTMLInputElement>(id)!;
    i.value = v;
    i.dispatchEvent(new Event('input'));
  }
  async function abrir(llenar = true) {
    const f = TestBed.createComponent(PersonaFormComponent);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    if (llenar) {
      poner(el, '#numero', '1-0234-0567');
      poner(el, '#nombre', 'Ana');
      poner(el, '#apellido1', 'Mora');
      await f.whenStable();
    }
    return { f, el };
  }
  const enviar = (el: HTMLElement) => el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

  it('Alta_valida_y_crea', async () => {
    const { f, el } = await abrir();
    enviar(el);
    const r = http.expectOne(url);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({
      tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-0234-0567', nombre: 'Ana', primerApellido: 'Mora',
    });
    r.flush({ id: 7 }, { status: 201, statusText: 'Created' });
    await f.whenStable();
    expect(nav).toHaveBeenCalledWith(['/personas', 7]);
  });

  it('Alta_sin_datos_obligatorios_no_llama_al_api', async () => {
    const { f, el } = await abrir(false);
    enviar(el);
    await f.whenStable();
    http.expectNone(url);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('obligatoria');
  });

  it('Alta_duplicada_muestra_el_error_409', async () => {
    const { f, el } = await abrir();
    enviar(el);
    http.expectOne(url).flush({ error: 'Ya existe un expediente activo con esa identificaci\u00f3n.' }, { status: 409, statusText: 'Conflict' });
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Ya existe un expediente activo');
    expect(nav).not.toHaveBeenCalled();
  });

  it('Alta_invalida_400_con_forma_error_muestra_el_mensaje', async () => {
    const { f, el } = await abrir();
    enviar(el);
    http.expectOne(url).flush({ error: 'El nombre es obligatorio.' }, { status: 400, statusText: 'Bad Request' });
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('El nombre es obligatorio');
  });

  it('Alta_invalida_400_muestra_el_mensaje_del_api', async () => {
    const { f, el } = await abrir();
    enviar(el);
    http.expectOne(url).flush({ errors: { unidadId: ['La unidad no existe en esta instituci\u00f3n.'] } }, { status: 400, statusText: 'Bad Request' });
    await f.whenStable();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('La unidad no existe');
  });
});
