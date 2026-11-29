import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { PersonasListaComponent } from './personas-lista';
import { environment } from '@env/environment';
import { InstitucionActualService } from '@core/institucion/institucion-actual.service';

const pers = (id: number, nombre: string) => ({
  id, tipoIdentificacion: 'Cedula', numeroIdentificacion: `1-000${id}`, nombre, primerApellido: 'Mora',
  segundoApellido: null, unidadId: 3, estado: 'Activo', fechaIngreso: '2020-01-01', fechaBaseAntiguedad: '2020-01-01',
});

describe('Directorio de personas', () => {
  let http: HttpTestingController;
  const base = `${environment.apiBase}/personas`;
  const esLista = (r: { url: string }) => r.url.split('?')[0] === base;
  const param = (r: { urlWithParams: string }, k: string) => new URL(r.urlWithParams, 'http://x').searchParams.get(k);

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('Lista_muestra_personas_y_pagina', async () => {
    const f = TestBed.createComponent(PersonasListaComponent);
    await f.whenStable();
    const r = http.expectOne(esLista);
    expect(param(r.request, 'estado')).toBe('Activo');
    expect(param(r.request, 'pagina')).toBe('1');
    r.flush({ items: [pers(1, 'Ana'), pers(2, 'Luis')], total: 45, pagina: 1, tamano: 20 });
    await new Promise(r => setTimeout(r));
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelectorAll('tbody tr').length).toBe(2);
    expect(el.textContent).toContain('Ana Mora');
    expect(el.textContent).toContain('1\u201320 de 45');
    const sig = [...el.querySelectorAll('button')].find(b => b.textContent?.includes('Siguiente'))!;
    sig.click();
    http.expectOne(x => esLista(x) && param(x, 'pagina') === '2')
      .flush({ items: [pers(3, 'Eva')], total: 45, pagina: 2, tamano: 20 });
    await new Promise(r => setTimeout(r));
    await f.whenStable();
    expect(el.textContent).toContain('Eva Mora');
    expect(el.textContent).toContain('21\u201340 de 45');
    expect(el.querySelector('a[href="/personas/3"]')).toBeTruthy();
  });

  it('Busca_por_texto_llama_al_api_con_q', async () => {
    const f = TestBed.createComponent(PersonasListaComponent);
    await f.whenStable();
    http.expectOne(esLista).flush({ items: [], total: 0, pagina: 1, tamano: 20 });
    await f.whenStable();
    vi.useFakeTimers();
    const i = (f.nativeElement as HTMLElement).querySelector<HTMLInputElement>('#busqueda')!;
    i.value = 'mora';
    i.dispatchEvent(new Event('input'));
    http.expectNone(esLista); // aun dentro de la espera
    vi.advanceTimersByTime(400);
    vi.useRealTimers();
    const r = http.expectOne(esLista);
    expect(param(r.request, 'q')).toBe('mora');
    expect(param(r.request, 'pagina')).toBe('1');
    r.flush({ items: [pers(1, 'Ana')], total: 1, pagina: 1, tamano: 20 });
  });

  it('Encabezado_usa_la_terminologia_de_la_institucion', async () => {
    TestBed.inject(InstitucionActualService).terminologia.set({ persona: 'colaborador', personas: 'colaboradores' });
    const f = TestBed.createComponent(PersonasListaComponent);
    await f.whenStable();
    http.expectOne(esLista).flush({ items: [], total: 3, pagina: 1, tamano: 20 });
    await new Promise(r => setTimeout(r));
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('h1')!.textContent).toContain('Colaboradores');
    expect(el.querySelector('.sub')!.textContent).toContain('3 colaboradores');
  });
});
