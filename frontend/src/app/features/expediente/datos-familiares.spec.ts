import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { Autorizacion } from '@core/auth/autorizacion';
import { environment } from '@env/environment';
import { DatosFamiliaresComponent } from './datos-familiares';

const base = `${environment.apiBase}/personas/7`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

describe('Datos familiares (dependientes y discapacidad)', () => {
  let http: HttpTestingController;
  let permisos: string[];

  beforeEach(() => {
    permisos = [];
    TestBed.configureTestingModule({
      providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting(),
        { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir() {
    const f = TestBed.createComponent(DatosFamiliaresComponent);
    f.componentRef.setInput('personaId', 7);
    await f.whenStable();
    return { f, el: f.nativeElement as HTMLElement };
  }

  it('Lista_los_dependientes_con_parentesco_y_carga_familiar', async () => {
    const { f, el } = await abrir();
    http.expectOne(`${base}/dependientes`).flush([
      { nombre: 'Ana Rodriguez', tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-1111-1111', parentesco: 'hijo',
        fechaNacimiento: '2015-03-09', esCargaFamiliar: true, tieneDiscapacidad: false },
    ]);
    await tick(f);
    const fila = el.querySelector('tbody tr')!.textContent!;
    expect(fila).toContain('Ana Rodriguez');
    expect(fila).toContain('Hijo(a)');
    expect(fila).toContain('09/03/2015');
    expect(fila).toContain('S\u00ed');
  });

  it('Sin_dependientes_muestra_el_vacio', async () => {
    const { f, el } = await abrir();
    http.expectOne(`${base}/dependientes`).flush([]);
    await tick(f);
    expect(el.textContent).toContain('Sin dependientes registrados.');
  });

  it('Error_al_cargar_dependientes_muestra_alerta', async () => {
    const { f, el } = await abrir();
    http.expectOne(`${base}/dependientes`).flush('x', { status: 500, statusText: 'Error' });
    await tick(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('No se pudieron cargar los dependientes.');
  });

  it('Sin_discapacidad_ver_no_pide_ni_muestra_la_condicion', async () => {
    const { f, el } = await abrir();
    http.expectOne(`${base}/dependientes`).flush([]);
    await tick(f);
    http.expectNone(`${base}/discapacidad`);
    expect(el.textContent).not.toContain('Confidencial');
  });

  it('Con_discapacidad_ver_muestra_la_condicion_y_404_es_sin_registro', async () => {
    permisos = ['discapacidad.ver'];
    const { f, el } = await abrir();
    http.expectOne(`${base}/dependientes`).flush([]);
    await tick(f);
    http.expectOne(`${base}/discapacidad`).flush('x', { status: 404, statusText: 'No' });
    await tick(f);
    expect(el.textContent).toContain('Confidencial');
    expect(el.textContent).toContain('Sin condici\u00f3n registrada.');
    // Sin discapacidad.gestionar no se ofrece registrar.
    expect([...el.querySelectorAll('button')].some(b => b.textContent?.includes('Registrar'))).toBe(false);
  });

  it('Guardar_exige_tipo_si_tiene_discapacidad_y_luego_hace_PUT', async () => {
    permisos = ['discapacidad.ver', 'discapacidad.gestionar'];
    const { f, el } = await abrir();
    http.expectOne(`${base}/dependientes`).flush([]);
    await tick(f);
    http.expectOne(`${base}/discapacidad`).flush('x', { status: 404, statusText: 'No' });
    await tick(f);

    [...el.querySelectorAll<HTMLButtonElement>('button')].find(b => b.textContent?.includes('Registrar'))!.click();
    await tick(f);
    const tiene = el.querySelector<HTMLSelectElement>('#dis-tiene')!;
    tiene.value = 'si'; tiene.dispatchEvent(new Event('change'));
    await tick(f);

    // Sin tipo: error y ninguna peticion.
    el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('El tipo de discapacidad es obligatorio.');
    http.expectNone(`${base}/discapacidad`);

    const tipo = el.querySelector<HTMLSelectElement>('#dis-tipo')!;
    tipo.value = 'visual'; tipo.dispatchEvent(new Event('change'));
    await tick(f);
    el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await tick(f);
    const r = http.expectOne(`${base}/discapacidad`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ tieneDiscapacidad: true, tipo: 'visual', descripcion: undefined, ajustesRazonables: undefined });
    r.flush({ tieneDiscapacidad: true, tipo: 'visual', confidencialidad: 'Confidencial', fechaActualizacion: '2026-12-27' });
    await tick(f);
    expect(el.textContent).toContain('Visual');
  });
});
