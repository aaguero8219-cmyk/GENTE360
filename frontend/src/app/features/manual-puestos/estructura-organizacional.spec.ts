import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EstructuraOrganizacionalComponent } from './estructura-organizacional';
import { SesionStore } from '@core/auth/sesion.store';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/manual-puestos`;

function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

const fila = (o: object) => ({
  plazaId: 1, puesto: 'P-1 Profesional', dependenciaId: 3, dependencia: 'Unidad PAD', unidadId: 4, unidad: 'Unidad HIJ',
  estado: 'Propiedad', congelada: false, titular: { id: 9, nombre: 'Luis Soto Rojas' }, condicionTitular: 'Propiedad',
  propietarioAusente: null, ausenciaActiva: null, pluses: [{ plusId: 7, codigo: 'ANUALIDAD', nombre: 'Anualidad' }], ...o,
});

const estructura = {
  puestos: [
    fila({ plazaId: 1, puesto: 'P-1 Profesional', estado: 'Propiedad' }),
    fila({ plazaId: 2, puesto: 'P-2 Profesional', estado: 'VacanteEnPropiedad', titular: null, condicionTitular: null, pluses: [] }),
    fila({ plazaId: 3, puesto: 'P-3 Profesional', estado: 'VacanteInterina', titular: null, condicionTitular: null,
      propietarioAusente: { id: 7, nombre: 'Ana Perez Mora' }, ausenciaActiva: { id: 5, desde: '2026-01-01', hasta: null, motivo: 'Incapacidad', observacion: null } }),
    fila({ plazaId: 4, puesto: 'P-4 Profesional', estado: 'Interino', congelada: true, titular: { id: 11, nombre: 'Marta Vega' }, condicionTitular: 'Plazo fijo' }),
  ],
  plazasSinClase: 2,
};

const resoluciones = {
  vigentes: [{ plusId: 7, codigo: 'ANUALIDAD', nombre: 'Anualidad', asignadoEn: '2026-12-28T19:00:00Z', observacion: 'Res 1' }],
  historial: [{ plusId: 7, codigo: 'ANUALIDAD', nombre: 'Anualidad', accion: 'asignado', fecha: '2026-12-28T19:00:00Z', usuarioId: 3, observacion: 'Res 1' }],
  disponibles: [{ plusId: 8, codigo: 'PROHIBICION', nombre: 'Prohibicion' }],
};

const titulares = [{
  nombramientoId: 31, persona: { id: 9, nombre: 'Luis Soto Rojas' }, desde: '2025-02-01', hasta: null, numeroAccionPersonal: 'AP-2025-1',
  sustitucion: true, condicion: 'Interino', solicitudId: 14, tipoMovimiento: 'Nombramiento interino', observacion: 'Cubre incapacidad',
}];

const PERMISOS = {
  ver: ['manual-puestos.ver'],
  todo: ['manual-puestos.ver', 'manual-puestos.gestionar', 'plazas.gestionar'],
};

describe('EstructuraOrganizacional', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function esperar(f: { whenStable(): Promise<unknown> }) {
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
  }

  async function abrir(permisos: string[], datos: object = estructura) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos }));
    const f = TestBed.createComponent(EstructuraOrganizacionalComponent);
    f.componentRef.setInput('claseId', 7);
    await f.whenStable();
    http.expectOne(`${base}/clases/7/estructura`).flush(datos);
    await esperar(f);
    return f;
  }

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const boton = (e: HTMLElement, texto: string) => [...e.querySelectorAll('button')].find((b) => (b.textContent ?? '').includes(texto) || b.getAttribute('aria-label') === texto);
  const botones = (e: HTMLElement, texto: string) => [...e.querySelectorAll('button')].filter((b) => (b.textContent ?? '').includes(texto) || b.getAttribute('aria-label') === texto);

  it('muestra_los_cuatro_estados', async () => {
    const f = await abrir(PERMISOS.ver);
    const estados = [...el(f).querySelectorAll('[data-testid="estado"]')].map((x) => x.textContent!.trim());
    expect(estados).toEqual(['Propiedad', 'Vacante en propiedad', 'Vacante interina', 'Interino']);
    expect(el(f).querySelectorAll('[data-testid="congelada"]').length).toBe(1);
    expect(el(f).textContent).toContain('Plazo fijo');
    expect(el(f).textContent).toContain('ANUALIDAD');
  });

  it('muestra_propietario_ausente', async () => {
    const f = await abrir(PERMISOS.ver);
    expect(el(f).textContent).toContain('Propietario ausente: Ana Perez Mora');
  });

  it('aviso_de_plazas_sin_clase', async () => {
    const f = await abrir(PERMISOS.ver);
    const aviso = el(f).querySelector('[data-testid="sin-clase"]')!;
    expect(aviso.textContent).toContain('2');
    expect(aviso.querySelector('a')!.getAttribute('href')).toBe('/plazas');
    http.verify();
  });

  it('sin_plazas_muestra_estado_vacio_y_sin_aviso', async () => {
    const f = await abrir(PERMISOS.ver, { puestos: [], plazasSinClase: 0 });
    expect(el(f).textContent).toContain('no tiene plazas');
    expect(el(f).querySelector('[data-testid="sin-clase"]')).toBeNull();
  });

  it('guardar_pluses_pide_observacion_por_cambio_y_envia_un_put', async () => {
    const f = await abrir(PERMISOS.todo);
    boton(el(f), 'Editar')!.click();
    await esperar(f);
    http.expectOne(`${base}/puestos/1/resoluciones`).flush(resoluciones);
    await esperar(f);
    // asigna el 8 y quita el 7
    el(f).querySelector<HTMLInputElement>('#plus-8')!.click();
    el(f).querySelector<HTMLInputElement>('#plus-7')!.click();
    await esperar(f);
    boton(el(f), 'Continuar')!.click();
    await esperar(f);
    // sin observaciones no se envia
    boton(el(f), 'Confirmar')!.click();
    http.expectNone(`${base}/puestos/1/resoluciones`);
    await esperar(f);
    expect(el(f).textContent).toContain('requiere una observaci');
    const escribir = (id: string, v: string) => {
      const i = el(f).querySelector<HTMLInputElement>(`#obs-${id}`)!;
      i.value = v;
      i.dispatchEvent(new Event('input'));
    };
    escribir('8', 'Resolucion RH 002');
    escribir('7', 'Fin de vigencia');
    await esperar(f);
    boton(el(f), 'Confirmar')!.click();
    const r = http.expectOne(`${base}/puestos/1/resoluciones`);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({
      asignar: [{ plusId: 8, observacion: 'Resolucion RH 002' }],
      quitar: [{ plusId: 7, observacion: 'Fin de vigencia' }],
    });
    r.flush({});
    await esperar(f);
    http.expectOne(`${base}/clases/7/estructura`).flush(estructura);
    await esperar(f);
  });

  it('historial_de_titulares_abre_y_lista', async () => {
    const f = await abrir(PERMISOS.ver);
    botones(el(f), 'Titulares de P-1 Profesional')[0].click();
    await esperar(f);
    http.expectOne(`${base}/puestos/1/titulares`).flush(titulares);
    await esperar(f);
    const t = el(f).textContent!;
    for (const s of ['Luis Soto Rojas', 'AP-2025-1', 'Nombramiento interino', 'Cubre incapacidad']) expect(t).toContain(s);
  });

  it('con_solo_ver_no_hay_acciones', async () => {
    const f = await abrir(PERMISOS.ver);
    for (const t of ['Editar', 'Registrar ausencia', 'Registrar reintegro']) expect(boton(el(f), t)).toBeUndefined();
    // la lectura (historiales) sigue disponible
    expect(boton(el(f), 'Titulares de P-1 Profesional')).toBeDefined();
  });

  it('registrar_ausencia_solo_en_propiedad_y_con_plazas_gestionar', async () => {
    const f = await abrir(PERMISOS.todo);
    expect(botones(el(f), 'Registrar ausencia').length).toBe(1);   // solo la fila Propiedad
    expect(botones(el(f), 'Registrar reintegro').length).toBe(1);  // solo la de ausencia activa
    boton(el(f), 'Registrar ausencia')!.click();
    await esperar(f);
    const m = el(f).querySelector<HTMLInputElement>('#aus-motivo')!;
    expect(m.maxLength).toBe(120);    // limite del API
    expect(el(f).querySelector<HTMLTextAreaElement>('#aus-obs')!.maxLength).toBe(1000);
    m.value = 'Incapacidad';
    m.dispatchEvent(new Event('input'));
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    const r = http.expectOne(`${base}/puestos/1/ausencias`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body.motivo).toBe('Incapacidad');
    r.flush({ id: 5, desde: '2026-12-28', hasta: null, motivo: 'Incapacidad', observacion: null }, { status: 201, statusText: 'Created' });
    await esperar(f);
    http.expectOne(`${base}/clases/7/estructura`).flush(estructura);
    await esperar(f);
  });

  it('con_gestionar_pero_sin_plazas_gestionar_no_hay_ausencia', async () => {
    const f = await abrir(['manual-puestos.ver', 'manual-puestos.gestionar']);
    expect(boton(el(f), 'Editar')).toBeDefined();
    expect(boton(el(f), 'Registrar ausencia')).toBeUndefined();
    expect(boton(el(f), 'Registrar reintegro')).toBeUndefined();
  });

  it('error_409_se_muestra', async () => {
    const f = await abrir(PERMISOS.todo);
    boton(el(f), 'Registrar reintegro')!.click();
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    const r = http.expectOne(`${base}/puestos/3/ausencias/5/reintegro`);
    expect(r.request.method).toBe('POST');
    r.flush({ mensaje: 'Primero cierre al sustituto.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(el(f).textContent).toContain('Primero cierre al sustituto.');
  });

  it('reintegro_programado_muestra_la_fecha_de_regreso_y_oculta_el_boton', async () => {
    const programado = {
      ...estructura,
      puestos: estructura.puestos.map((p) => p.plazaId === 3
        ? { ...p, ausenciaActiva: { id: 5, desde: '2026-01-01', hasta: '2027-01-09', motivo: null, observacion: null } } : p),
    };
    const f = await abrir(PERMISOS.todo, programado);
    expect(boton(el(f), 'Registrar reintegro')).toBeUndefined();
    // hasta es el ultimo dia ausente: el titular regresa el dia siguiente
    expect(el(f).querySelector('[data-testid="reintegro-programado"]')!.textContent).toContain('Reintegro programado: 2027-01-10');
  });

  it('reintegro_pide_la_fecha_de_regreso_posterior_al_inicio', async () => {
    const f = await abrir(PERMISOS.todo);
    expect(el(f).querySelector('[data-testid="reintegro-programado"]')).toBeNull();
    boton(el(f), 'Registrar reintegro')!.click();
    await esperar(f);
    const dialogo = el(f).querySelector<HTMLElement>('[role="dialog"]')!;
    expect(dialogo.querySelector('label[for="aus-fecha"]')!.textContent).toContain('Fecha de regreso del titular');
    const fecha = dialogo.querySelector<HTMLInputElement>('#aus-fecha')!;
    expect(fecha.getAttribute('min')).toBe('2026-01-02');
    fecha.value = '2026-01-01';
    fecha.dispatchEvent(new Event('input'));
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    await esperar(f);
    http.expectNone((r) => r.method === 'POST');
    expect(dialogo.textContent).toContain('posterior al inicio');
    fecha.value = '2026-01-02';
    fecha.dispatchEvent(new Event('input'));
    await esperar(f);
    boton(el(f), 'Guardar')!.click();
    const r = http.expectOne(`${base}/puestos/3/ausencias/5/reintegro`);
    expect(r.request.body).toEqual({ fecha: '2026-01-02' });
    r.flush(null, { status: 204, statusText: 'No Content' });
    await esperar(f);
    http.expectOne(`${base}/clases/7/estructura`).flush(estructura);
    await esperar(f);
  });

  it('una_respuesta_vieja_no_pisa_la_estructura_cuando_cambia_la_clase', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos: PERMISOS.ver }));
    const f = TestBed.createComponent(EstructuraOrganizacionalComponent);
    f.componentRef.setInput('claseId', 7);
    await f.whenStable();
    const vieja = http.expectOne(`${base}/clases/7/estructura`);
    f.componentRef.setInput('claseId', 8);
    await f.whenStable();
    http.expectOne(`${base}/clases/8/estructura`).flush({ plazasSinClase: 0, puestos: [fila({ plazaId: 20, puesto: 'CLASE-8' })] });
    await esperar(f);
    vieja.flush(estructura);
    await esperar(f);
    expect(el(f).textContent).toContain('CLASE-8');
    expect(el(f).textContent).not.toContain('P-2 Profesional');
  });

  it('el_historial_de_resoluciones_muestra_la_accion_en_espanol_y_el_foco_vuelve_al_cerrar', async () => {
    const f = await abrir(PERMISOS.ver);
    const disparador = botones(el(f), 'Resoluciones de P-1 Profesional')[0];
    disparador.focus();
    disparador.click();
    await esperar(f);
    http.expectOne(`${base}/puestos/1/resoluciones`).flush({
      ...resoluciones, historial: [resoluciones.historial[0], { ...resoluciones.historial[0], accion: 'retirado' }],
    });
    await esperar(f);
    const dialogo = el(f).querySelector<HTMLElement>('[role="dialog"]')!;
    expect(dialogo.textContent).toContain('Asignado');
    expect(dialogo.textContent).toContain('Retirado');
    expect(dialogo.contains(document.activeElement)).toBe(true);
    dialogo.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await esperar(f);
    expect(el(f).querySelector('[role="dialog"]')).toBeNull();
    expect(document.activeElement).toBe(disparador);
  });
});
