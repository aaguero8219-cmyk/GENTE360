import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { PlazaFormComponent } from './plaza-form';
import { PlazasApi } from '@core/api/plazas.api';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };

async function abrir() {
  const crear = vi.fn(async (_dto: unknown) => ({ id: 9 }));
  TestBed.configureTestingModule({
    providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: PlazasApi, useValue: { crear } }],
  });
  const http = TestBed.inject(HttpTestingController);
  const f = TestBed.createComponent(PlazaFormComponent);
  await f.whenStable();
  http.expectOne(`${api}/catalogos/clases-puesto`).flush([
    { id: 1, codigo: 'PROF2', nombre: 'Profesional 2', activo: true },
    { id: 5, codigo: 'VIEJA', nombre: 'Inactiva', activo: false },
  ]);
  http.expectOne(`${api}/catalogos/especialidades`).flush([
    { id: 2, codigo: 'ADM', nombre: 'Administracion', claseDePuestoId: 1, activo: true },
    { id: 4, codigo: 'ING', nombre: 'Ingenieria', claseDePuestoId: 9, activo: true },
  ]);
  http.expectOne(`${api}/catalogos/categorias-salariales`).flush([{ id: 3, codigoCategoria: 'C-12', nivelSalarial: 'Alto', activo: true }]);
  await tick(f);
  f.detectChanges();
  return { f, el: f.nativeElement as HTMLElement, crear, http };
}

function llenar(el: HTMLElement, id: string, valor: string) {
  const i = el.querySelector(`#${id}`) as HTMLInputElement;
  i.value = valor;
  i.dispatchEvent(new Event('input'));
}

function elegir(el: HTMLElement, id: string, texto: string) {
  const s = el.querySelector(`#${id}`) as HTMLSelectElement;
  s.selectedIndex = Array.from(s.options).findIndex((o) => (o.textContent ?? '').includes(texto));
  s.dispatchEvent(new Event('change'));
}

const opciones = (el: HTMLElement, id: string) =>
  Array.from((el.querySelector(`#${id}`) as HTMLSelectElement).options).map((o) => o.textContent ?? '');

describe('PlazaForm', () => {
  it('valida los obligatorios antes de llamar a crear', async () => {
    const { f, el, crear } = await abrir();
    (el.querySelector('button[type="submit"]') as HTMLButtonElement).click();
    f.detectChanges();
    expect(crear).not.toHaveBeenCalled();
    const alerta = el.querySelector('[role="alert"]')?.textContent ?? '';
    expect(alerta).toContain('n\u00famero');
    expect(alerta).toContain('clase');
    expect(alerta).toContain('justificaci\u00f3n');
  });

  it('con los datos completos llama a crear sin campos de clasificacion si no se eligieron', async () => {
    const { f, el, crear } = await abrir();
    llenar(el, 'numero', 'P-100');
    llenar(el, 'clase', 'Profesional 1');
    llenar(el, 'jornada', 'Completa');
    llenar(el, 'justificacion', 'Plaza nueva');
    f.detectChanges();
    (el.querySelector('button[type="submit"]') as HTMLButtonElement).click();
    await tick(f);
    expect(crear).toHaveBeenCalledTimes(1);
    const dto = crear.mock.calls[0][0] as Record<string, unknown>;
    expect(dto['numero']).toBe('P-100');
    expect(dto['condicion']).toBe('Propiedad');
    expect(dto).not.toHaveProperty('claseDePuestoId');
    expect(dto).not.toHaveProperty('programa');
  });

  it('carga los tres catalogos y muestra solo las filas activas como "codigo \u2014 nombre"', async () => {
    const { el } = await abrir();
    const clases = opciones(el, 'cl-clase');
    expect(clases).toContain('PROF2 \u2014 Profesional 2');
    expect(clases.join('|')).not.toContain('VIEJA');
    expect(opciones(el, 'cl-especialidad')).toContain('ADM \u2014 Administracion');
    expect(opciones(el, 'cl-categoria')).toContain('C-12 \u2014 Alto');
  });

  it('al elegir una clase filtra las especialidades a las de esa clase', async () => {
    const { f, el } = await abrir();
    expect(opciones(el, 'cl-especialidad').join('|')).toContain('Ingenieria');
    elegir(el, 'cl-clase', 'PROF2');
    f.detectChanges();
    const esp = opciones(el, 'cl-especialidad').join('|');
    expect(esp).toContain('Administracion');
    expect(esp).not.toContain('Ingenieria');
  });

  it('envia los ids clasificados y el codigo presupuestario en el alta', async () => {
    const { f, el, crear } = await abrir();
    llenar(el, 'numero', 'P-101');
    llenar(el, 'clase', 'Profesional 2');
    llenar(el, 'jornada', 'Completa');
    llenar(el, 'justificacion', 'Plaza clasificada');
    elegir(el, 'cl-clase', 'PROF2');
    f.detectChanges();
    elegir(el, 'cl-especialidad', 'ADM');
    elegir(el, 'cl-categoria', 'C-12');
    llenar(el, 'cl-programa', ' 01 ');
    llenar(el, 'cl-subprograma', '02');
    llenar(el, 'cl-actividad', '03');
    llenar(el, 'cl-subpartida', '10101');
    llenar(el, 'cl-fuenteFinanciamiento', '001');
    f.detectChanges();
    (el.querySelector('button[type="submit"]') as HTMLButtonElement).click();
    await tick(f);
    expect(crear).toHaveBeenCalledTimes(1);
    expect(crear.mock.calls[0][0]).toMatchObject({
      numero: 'P-101', claseDePuestoId: 1, especialidadId: 2, categoriaSalarialId: 3,
      programa: '01', subprograma: '02', actividad: '03', subpartida: '10101', fuenteFinanciamiento: '001',
    });
  });
});
