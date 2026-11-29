import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CeseFormComponent } from './cese-form';
import { NombramientoFormComponent } from './nombramiento-form';
import { environment } from '@env/environment';

const api = environment.apiBase;

function poner(el: HTMLElement, id: string, v: string) {
  const i = el.querySelector<HTMLInputElement | HTMLSelectElement>('#' + id)!;
  i.value = v;
  i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input'));
}
const enviar = (el: HTMLElement) => el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

describe('Nombramiento y cese', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('Cese_pide_motivo_y_marca_pasivo', async () => {
    const f = TestBed.createComponent(CeseFormComponent);
    f.componentRef.setInput('personaId', 7);
    const ceses: number[] = [];
    f.componentInstance.cesado.subscribe(() => ceses.push(1));
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    enviar(el);
    await f.whenStable();
    http.expectNone(`${api}/personas/7/cese`);
    expect(el.textContent).toContain('El motivo es obligatorio');

    poner(el, 'motivo', 'Renuncia');
    poner(el, 'fecha', '2026-11-30');
    poner(el, 'accion', 'AP-123');
    await f.whenStable();
    enviar(el);
    const r = http.expectOne(`${api}/personas/7/cese`);
    expect(r.request.body).toEqual({ motivo: 'Renuncia', fecha: '2026-11-30', numeroAccionPersonal: 'AP-123' });
    r.flush({ id: 1 }, { status: 201, statusText: 'Created' });
    await f.whenStable();
    expect(el.textContent).toContain('Pasivo');
    expect(ceses.length).toBe(1);
  });

  it('Nombramiento_solapado_muestra_el_mensaje_409', async () => {
    const f = TestBed.createComponent(NombramientoFormComponent);
    f.componentRef.setInput('personaId', 7);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    poner(el, 'puesto', 'Profesional 2');
    poner(el, 'clase', 'Profesional');
    poner(el, 'jornada', 'Tiempo completo');
    poner(el, 'condicion', 'Propiedad');
    await f.whenStable();
    enviar(el);
    const r = http.expectOne(`${api}/personas/7/nombramientos`);
    expect(r.request.body).toEqual({ puesto: 'Profesional 2', clase: 'Profesional', jornada: 'Tiempo completo', condicion: 'Propiedad' });
    r.flush({ error: 'El nombramiento se traslapa con otro nombramiento de la persona.' }, { status: 409, statusText: 'Conflict' });
    await f.whenStable();
    expect(el.textContent).toContain('se traslapa');
  });
});
