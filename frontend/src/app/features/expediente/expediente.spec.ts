import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, ParamMap, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { ExpedienteComponent } from './expediente';
import { environment } from '@env/environment';
import { Autorizacion } from '@core/auth/autorizacion';
import { atenderDatosFamiliares } from './expediente.testing';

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
  let params: BehaviorSubject<ParamMap>;
  let permisos: string[];

  beforeEach(() => {
    params = new BehaviorSubject(convertToParamMap({ id: '7' }));
    permisos = [];
    TestBed.configureTestingModule({
      providers: [proveerStepUpDirecto(), provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { paramMap: params.asObservable() } },
        { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { atenderDatosFamiliares(http); http.verify(); });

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

  it('Cambiar_el_id_de_ruta_recarga_y_limpia_el_estado', async () => {
    const { f, el } = await abrir();
    pestana(el, 'Documentos').click();
    http.expectOne(`${base}/documentos`).flush([{ id: 1, personaId: 7, nombre: 'titulo.pdf' }]);
    await tick(f);
    params.next(convertToParamMap({ id: '9' }));
    const r = http.expectOne(`${environment.apiBase}/personas/9/expediente`);
    r.flush({ ...resumen, persona: { ...resumen.persona, id: 9, nombre: 'Eva' } });
    await tick(f);
    expect(el.textContent).toContain('Eva Rodriguez Mora');
    expect(el.textContent).not.toContain('Luis');
    expect(pestana(el, 'Resumen 360').getAttribute('aria-selected')).toBe('true');
    pestana(el, 'Documentos').click();
    http.expectOne(`${environment.apiBase}/personas/9/documentos`).flush([]);
    await tick(f);
    expect(el.textContent).not.toContain('titulo.pdf');
  });

  it('Respuesta_lenta_del_id_anterior_no_pisa_al_nuevo', async () => {
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    const vieja = http.expectOne(`${base}/expediente`);
    params.next(convertToParamMap({ id: '9' }));
    const nueva = http.expectOne(`${environment.apiBase}/personas/9/expediente`);
    nueva.flush({ ...resumen, persona: { ...resumen.persona, id: 9, nombre: 'Eva' } });
    await tick(f);
    vieja.flush(resumen);
    await tick(f);
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Eva Rodriguez Mora');
    expect(el.textContent).not.toContain('Luis');
  });

  it('Id_no_numerico_no_hace_peticiones_y_muestra_error', async () => {
    params.next(convertToParamMap({ id: 'abc' }));
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectNone(r => r.url.includes('NaN') || r.url.includes('/personas/'));
    await tick(f);
    expect((f.nativeElement as HTMLElement).querySelector('[role="alert"]')).toBeTruthy();
  });

  it('Pestana_cargada_no_repite_peticion_y_Reintentar_recarga', async () => {
    const { f, el } = await abrir();
    pestana(el, 'Nombramientos').click();
    http.expectOne(`${base}/nombramientos`).flush([]);
    await tick(f);
    pestana(el, 'Resumen 360').click();
    pestana(el, 'Nombramientos').click();
    http.expectNone(`${base}/nombramientos`);
    pestana(el, 'Atestados').click();
    http.expectOne(`${base}/atestados`).flush('x', { status: 500, statusText: 'Error' });
    await tick(f);
    const reintentar = [...el.querySelectorAll('button')].find(b => b.textContent?.includes('Reintentar'))!;
    reintentar.click();
    http.expectOne(`${base}/atestados`).flush({ grados: [], certificaciones: [], capacitaciones: [], experiencias: [], idiomas: [] });
    await tick(f);
    expect(el.querySelector('[role="alert"]')).toBeNull();
    const panel = el.querySelector('[role="tabpanel"]')!;
    expect(panel.getAttribute('aria-labelledby')).toBe(pestana(el, 'Atestados').id);
    expect(pestana(el, 'Atestados').getAttribute('aria-controls')).toBe(panel.id);
  });

  describe('verificacion y edicion de atestados', () => {
    const vacios = { grados: [], certificaciones: [], capacitaciones: [], experiencias: [], idiomas: [] };
    const idioma = (estado: string, extra: object = {}) => ({
      tipo: 'idioma', id: 5, personaId: 7, nombre: 'Ingl\u00e9s', nivel: 'B2', constancia: 'C-1', estadoVerificacion: estado, ...extra,
    });
    async function conAtestados(estado: string, extra: object = {}) {
      const { f, el } = await abrir();
      pestana(el, 'Atestados').click();
      http.expectOne(`${base}/atestados`).flush({ ...vacios, idiomas: [idioma(estado, extra)] });
      await tick(f);
      f.detectChanges();
      return { f, el };
    }
    const btn = (el: HTMLElement, n: string) => el.querySelector<HTMLButtonElement>(`button[name="${n}"]`);
    async function recargar(f: { whenStable(): Promise<unknown> }, estado = 'Pendiente') {
      http.expectOne(`${base}/expediente`).flush(resumen);
      http.expectOne(`${base}/atestados`).flush({ ...vacios, idiomas: [idioma(estado)] });
      await tick(f);
    }

    it('La_fila_muestra_la_observacion_y_quien_verifico', async () => {
      const { el } = await conAtestados('Verificado', { observacion: 'Falta la constancia', verificadoPor: 3, fechaVerificacion: '2026-11-20T10:00:00Z' });
      expect(el.textContent).toContain('Verificado');
      expect(el.textContent).toContain('Falta la constancia');
      expect(el.textContent).toContain('usuario 3');
      expect(el.textContent).toContain('20 nov 2026');
    });

    it('Sin_permisos_no_se_muestra_ninguna_accion', async () => {
      const { el } = await conAtestados('RequiereSubsanacion');
      for (const n of ['tomar', 'verificar', 'rechazar', 'subsanar', 'editar', 'reenviar']) expect(btn(el, n)).toBeNull();
    });

    it('Verificar_postea_a_la_ruta_plural_y_recarga', async () => {
      permisos = ['atestados.verificar'];
      const { f, el } = await conAtestados('Pendiente');
      expect(btn(el, 'editar')).toBeNull();
      btn(el, 'verificar')!.click();
      const r = http.expectOne(`${base}/atestados/idiomas/5/verificar`);
      expect(r.request.method).toBe('POST');
      r.flush(null);
      await tick(f);
      await recargar(f, 'Verificado');
      expect(el.textContent).toContain('Atestado verificado.');
    });

    it('Rechazar_abre_el_motivo_y_lo_envia', async () => {
      permisos = ['atestados.verificar'];
      const { f, el } = await conAtestados('Pendiente');
      btn(el, 'rechazar')!.click();
      await f.whenStable();
      f.detectChanges();
      const ta = el.querySelector<HTMLTextAreaElement>('textarea')!;
      ta.value = 'Documento ilegible';
      ta.dispatchEvent(new Event('input'));
      await f.whenStable();
      el.querySelector<HTMLFormElement>('g360-motivo-form form')!.dispatchEvent(new Event('submit'));
      const r = http.expectOne(`${base}/atestados/idiomas/5/rechazar`);
      expect(r.request.body).toEqual({ motivo: 'Documento ilegible' });
      r.flush(null);
      await tick(f);
      await recargar(f, 'Rechazado');
    });

    it('Con_expediente_editar_pero_sin_verificar_no_hay_acciones_de_verificador_ni_edicion_en_Pendiente', async () => {
      permisos = ['expediente.editar'];
      const a = await conAtestados('Pendiente');
      expect(btn(a.el, 'editar')).toBeNull();
      expect(btn(a.el, 'tomar')).toBeNull();
    });

    it('Editar_abre_el_formulario_prellenado_y_hace_PUT', async () => {
      permisos = ['expediente.editar'];
      const { f, el } = await conAtestados('RequiereSubsanacion');
      btn(el, 'editar')!.click();
      await f.whenStable();
      f.detectChanges();
      for (const c of ['niveles-academicos', 'instituciones-educativas', 'paises']) http.expectOne(`${environment.apiBase}/catalogos/${c}`).flush([]);
      await tick(f);
      f.detectChanges();
      expect(el.querySelector<HTMLInputElement>('#f-nombre')!.value).toBe('Ingl\u00e9s');
      expect(el.querySelector<HTMLSelectElement>('#tipo')!.disabled).toBe(true);
      el.querySelector<HTMLFormElement>('g360-atestado-form form')!.dispatchEvent(new Event('submit'));
      const r = http.expectOne(`${base}/atestados/idiomas/5`);
      expect(r.request.method).toBe('PUT');
      expect(r.request.body).toEqual({ nombre: 'Ingl\u00e9s', nivel: 'B2', constancia: 'C-1' });
      r.flush(null, { status: 204, statusText: 'No Content' });
      await tick(f);
      await recargar(f);
    });

    it('Reenviar_postea_a_reenviar_en_subsanacion', async () => {
      permisos = ['expediente.editar'];
      const { f, el } = await conAtestados('RequiereSubsanacion');
      btn(el, 'reenviar')!.click();
      const r = http.expectOne(`${base}/atestados/idiomas/5/reenviar`);
      expect(r.request.method).toBe('POST');
      r.flush(null, { status: 204, statusText: 'No Content' });
      await tick(f);
      await recargar(f);
    });

    it('Verificado_permite_Editar_pero_no_Reenviar', async () => {
      permisos = ['expediente.editar'];
      const { el } = await conAtestados('Verificado');
      expect(btn(el, 'editar')).toBeTruthy();
      expect(btn(el, 'reenviar')).toBeNull();
    });

    it('No_muestra_Verificado_por_en_un_atestado_rechazado', async () => {
      const { el } = await conAtestados('Rechazado', { observacion: 'Ilegible', verificadoPor: 3, fechaVerificacion: '2026-11-20T10:00:00Z' });
      expect(el.textContent).toContain('Ilegible');
      expect(el.textContent).not.toContain('Verificado por');
    });

    it('Editar_experiencia_prellena_tipo_desde_tipoExperiencia_y_el_PUT_lleva_tipo', async () => {
      permisos = ['expediente.editar'];
      const { f, el } = await abrir();
      pestana(el, 'Atestados').click();
      http.expectOne(`${base}/atestados`).flush({ ...vacios, experiencias: [{
        tipo: 'experiencia', id: 8, personaId: 7, empleador: 'ICE', puesto: 'Analista', tipoExperiencia: 'Profesional',
        fechaInicio: '2020-01-01', interna: true, sectorPublico: true, estadoVerificacion: 'RequiereSubsanacion' }] });
      await tick(f);
      f.detectChanges();
      btn(el, 'editar')!.click();
      await f.whenStable();
      f.detectChanges();
      for (const c of ['niveles-academicos', 'instituciones-educativas', 'paises']) http.expectOne(`${environment.apiBase}/catalogos/${c}`).flush([]);
      await tick(f);
      f.detectChanges();
      expect(el.querySelector<HTMLSelectElement>('#f-tipo')!.value).toBe('Profesional');
      el.querySelector<HTMLFormElement>('g360-atestado-form form')!.dispatchEvent(new Event('submit'));
      const r = http.expectOne(`${base}/atestados/experiencias/8`);
      expect(r.request.method).toBe('PUT');
      expect(r.request.body).toEqual({ empleador: 'ICE', puesto: 'Analista', tipo: 'Profesional', fechaInicio: '2020-01-01', interna: true, sectorPublico: true });
      r.flush(null, { status: 204, statusText: 'No Content' });
      await tick(f);
      http.expectOne(`${base}/expediente`).flush(resumen);
      http.expectOne(`${base}/atestados`).flush(vacios);
      await tick(f);
    });
  });
});
