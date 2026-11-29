import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { ExpedienteComponent } from './expediente';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/personas/7`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

const resumen = {
  persona: { id: 7, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-1234-5678', nombre: 'Luis', primerApellido: 'Rodriguez',
    segundoApellido: 'Mora', estado: 'Activo', fechaIngreso: '2017-02-12', fechaBaseAntiguedad: '2017-02-12' },
  fecha: '2026-11-28',
  nombramientoVigente: { id: 1, puesto: 'Profesional de TI 2', clase: 'Profesional', unidadId: 3, jornada: 'Tiempo completo',
    condicion: 'Propiedad', vigenciaDesde: '2021-01-01', vigenciaHasta: null },
  antiguedad: { anios: 9, meses: 9, semanas: 2, dias: 1, diasTotales: 3600, diasNoComputables: 0 },
  atestados: { grados: 2, certificaciones: 1, capacitaciones: 0, experiencias: 0, idiomas: 0, total: 3, porEstado: { Pendiente: 2, Verificado: 1 } },
  documentos: 2,
};

describe('Expediente 360', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: new Map([['id', '7']]) } } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir() {
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${base}/expediente`).flush(resumen);
    await tick(f);
    return { f, el: f.nativeElement as HTMLElement };
  }
  const pestana = (el: HTMLElement, texto: string) =>
    [...el.querySelectorAll<HTMLElement>('[role="tab"]')].find(t => t.textContent?.includes(texto))!;

  it('Expediente_carga_resumen_y_muestra_antiguedad_y_nombramiento_vigente', async () => {
    const { el } = await abrir();
    expect(el.textContent).toContain('Luis Rodriguez Mora');
    expect(el.textContent).toContain('Activo');
    expect(el.textContent).toContain('Propiedad');
    expect(el.textContent).toContain('1-1234-5678');
    expect(el.textContent).toContain('Profesional de TI 2');
    expect(el.textContent).toContain('9 a \u00b7 9 m \u00b7 15 d');
    for (const t of ['Resumen 360', 'Nombramientos', 'Atestados', 'Documentos', 'L\u00ednea de tiempo'])
      expect(pestana(el, t)).toBeTruthy();
  });

  it('Pestana_atestados_muestra_estado_de_verificacion', async () => {
    const { f, el } = await abrir();
    pestana(el, 'Atestados').click();
    http.expectOne(`${base}/atestados`).flush({
      grados: [{ tipo: 'grado', id: 1, personaId: 7, carrera: 'Inform\u00e1tica', titulo: 'Maestr\u00eda en Gerencia de TI', fechaObtencion: '2022-11-18', estadoVerificacion: 'Pendiente' }],
      certificaciones: [{ tipo: 'certificacion', id: 2, personaId: 7, nombre: 'Scrum Master', entidadEmisora: 'Scrum Alliance', fechaEmision: '2023-05-12', estadoVerificacion: 'Verificado' }],
      capacitaciones: [], experiencias: [], idiomas: [],
    });
    await tick(f);
    const filas = el.querySelectorAll('tbody tr');
    expect(filas.length).toBe(2);
    expect(el.textContent).toContain('Maestr\u00eda en Gerencia de TI');
    expect(el.textContent).toContain('Pendiente');
    expect(el.textContent).toContain('Verificado');
    expect(el.textContent).toContain('Scrum Alliance');
  });

  it('Linea_tiempo_se_muestra_en_orden', async () => {
    const { f, el } = await abrir();
    pestana(el, 'L\u00ednea de tiempo').click();
    http.expectOne(`${base}/linea-tiempo`).flush([
      { fecha: '2017-02-12', tipo: 'Ingreso', descripcion: 'Ingreso a la instituci\u00f3n' },
      { fecha: '2021-01-01', tipo: 'Nombramiento', descripcion: 'Nombramiento: Profesional de TI 2' },
      { fecha: '2022-11-18', tipo: 'Grado', descripcion: 'Maestr\u00eda en Gerencia de TI' },
    ]);
    await tick(f);
    const items = [...el.querySelectorAll('.tl-i h4')].map(h => h.textContent?.trim());
    expect(items).toEqual(['Ingreso a la instituci\u00f3n', 'Nombramiento: Profesional de TI 2', 'Maestr\u00eda en Gerencia de TI']);
  });

  it('Pestana_documentos_lista_y_error_en_otra_pestana_no_rompe', async () => {
    const { f, el } = await abrir();
    pestana(el, 'Documentos').click();
    http.expectOne(`${base}/documentos`).flush([{ id: 1, personaId: 7, nombre: 'titulo.pdf', huellaSha256: 'a3f9c21e0000', tamanoBytes: 2048 }]);
    await tick(f);
    expect(el.textContent).toContain('titulo.pdf');
    pestana(el, 'Nombramientos').click();
    http.expectOne(`${base}/nombramientos`).flush('x', { status: 500, statusText: 'Error' });
    await tick(f);
    expect(el.querySelector('[role="alert"]')).toBeTruthy();
  });

  it('Error_al_cargar_el_resumen_muestra_alerta', async () => {
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${base}/expediente`).flush('x', { status: 404, statusText: 'No' });
    await tick(f);
    expect((f.nativeElement as HTMLElement).querySelector('[role="alert"]')).toBeTruthy();
  });
});
