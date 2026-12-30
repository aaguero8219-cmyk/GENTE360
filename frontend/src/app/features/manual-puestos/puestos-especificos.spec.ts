import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { PuestosEspecificosComponent } from './puestos-especificos';
import { PuestoEspecificoDetalleComponent } from './puesto-especifico-detalle';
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
  propietarioAusente: null, ausenciaActiva: null, pluses: [{ plusId: 7, codigo: 'ANUALIDAD', nombre: 'Anualidad' }], manualFinalizado: false, ...o,
});

const estructura = {
  puestos: [fila({ plazaId: 1 }), fila({ plazaId: 2, puesto: 'P-2 Profesional', estado: 'VacanteEnPropiedad', titular: null, condicionTitular: null, pluses: [] })],
  plazasSinClase: 0,
};

const grados = [
  { id: 2, nombre: 'Licenciatura', tipoCategoria: 'Profesional', activo: true },
  { id: 3, nombre: 'Bachillerato', tipoCategoria: 'Profesional', activo: true },
  { id: 4, nombre: 'Tecnico antiguo', tipoCategoria: 'Tecnico', activo: false },
];

const linea = (id: number, tipo: string, texto: string, g: number | null = null, nombre: string | null = null) =>
  ({ id, tipo, gradoAcademicoId: g, gradoAcademico: nombre, texto, orden: 0 });

const especifico = (o: object = {}) => ({
  puesto: fila({}), colegioProfesional: true, finalizado: false,
  requisitos: [
    linea(5, 'Academico', 'Informatica', 2, 'Licenciatura'),
    linea(6, 'Experiencia', 'A'), linea(7, 'Experiencia', 'B'),
    linea(8, 'Capacitacion', 'Curso X'),
  ], ...o,
});

const PERMISOS = { ver: ['manual-puestos.ver'], gestionar: ['manual-puestos.ver', 'manual-puestos.gestionar'] };

describe('PuestosEspecificos', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  async function esperar(f: { whenStable(): Promise<unknown> }) {
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
  }
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const boton = (e: HTMLElement, texto: string) => [...e.querySelectorAll('button')].find((b) => (b.textContent ?? '').includes(texto) || b.getAttribute('aria-label') === texto);

  async function indice(permisos: string[]) {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos }));
    const f = TestBed.createComponent(PuestosEspecificosComponent);
    f.componentRef.setInput('claseId', 7);
    await f.whenStable();
    http.expectOne(`${base}/clases/7/estructura`).flush(estructura);
    await esperar(f);
    return f;
  }

  /** Abre el detalle del primer puesto con la accion indicada y responde las dos cargas. */
  async function detalle(f: Awaited<ReturnType<typeof indice>>, accion: string, datos: object = especifico()) {
    boton(el(f), accion)!.click();
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush(datos);
    http.expectOne(`${base}/catalogo-grados`).flush(grados);
    await esperar(f);
  }

  it('indice_lista_puestos_con_estado_y_titular', async () => {
    const f = await indice(PERMISOS.ver);
    const filas = [...el(f).querySelectorAll('tbody tr')];
    expect(filas.length).toBe(2);
    expect(filas[0].textContent).toContain('P-1 Profesional');
    expect(filas[0].textContent).toContain('Propiedad');
    expect(filas[0].textContent).toContain('Luis Soto Rojas');
    expect(filas[1].textContent).toContain('Vacante en propiedad');
    expect(boton(el(f), 'Ver detalle')).toBeTruthy();
  });

  it('ver_detalle_es_solo_lectura', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Ver detalle');
    const e = el(f);
    expect(e.textContent).toContain('Anualidad');
    expect([...e.querySelectorAll<HTMLInputElement>('input[data-testid="texto"]')].map((i) => i.value)).toContain('Informatica');
    const campos = [...e.querySelectorAll<HTMLInputElement | HTMLSelectElement>('input, select')].filter((i) => i.getAttribute('type') !== 'search');
    expect(campos.length).toBeGreaterThan(0);
    expect(campos.every((c) => c.disabled)).toBe(true);
    expect(boton(e, 'Agregar')).toBeUndefined();
    expect(boton(e, 'Guardar')).toBeUndefined();
    expect(boton(e, 'Editar')).toBeTruthy();
  });

  it('editar_agrega_quita_y_reordena', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar');
    const e = el(f);
    // Experiencia: subir la segunda linea (B) por encima de A.
    const exp = e.querySelector<HTMLElement>('[data-testid="tabla-Experiencia"]')!;
    exp.querySelectorAll<HTMLButtonElement>('button[aria-label="Subir"]')[1].click();
    await esperar(f);
    // Capacitacion: quitar su unica linea.
    e.querySelector<HTMLElement>('[data-testid="tabla-Capacitacion"]')!.querySelector<HTMLButtonElement>('button[aria-label="Quitar"]')!.click();
    await esperar(f);
    // Legal: agregar una linea con texto.
    const legal = e.querySelector<HTMLElement>('[data-testid="tabla-Legal"]')!;
    [...legal.querySelectorAll('button')].find((b) => b.textContent!.includes('Agregar'))!.click();
    await esperar(f);
    const txt = legal.querySelector<HTMLInputElement>('input[data-testid="texto"]')!;
    txt.value = 'Ley X';
    txt.dispatchEvent(new Event('input'));
    await esperar(f);
    boton(e, 'Guardar')!.click();
    await f.whenStable();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${base}/puestos/1/especifico`);
    expect(put.request.body).toEqual({
      colegioProfesional: true,
      requisitos: [
        { id: 5, tipo: 'Academico', gradoAcademicoId: 2, texto: 'Informatica' },
        { id: 7, tipo: 'Experiencia', gradoAcademicoId: null, texto: 'B' },
        { id: 6, tipo: 'Experiencia', gradoAcademicoId: null, texto: 'A' },
        { tipo: 'Legal', gradoAcademicoId: null, texto: 'Ley X' },
      ],
    });
    put.flush(null, { status: 204, statusText: 'No Content' });
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush(especifico());
    await esperar(f);
    expect(boton(e, 'Guardar')).toBeUndefined();
  });

  it('academico_exige_grado', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar');
    const e = el(f);
    const aca = e.querySelector<HTMLElement>('[data-testid="tabla-Academico"]')!;
    [...aca.querySelectorAll('button')].find((b) => b.textContent!.includes('Agregar'))!.click();
    await esperar(f);
    boton(e, 'Guardar')!.click();
    await esperar(f);
    http.expectNone((r) => r.method === 'PUT');
    expect(aca.textContent).toContain('grado');
    expect(aca.querySelector('[role="alert"]')).toBeTruthy();
  });

  it('no_guarda_con_lineas_vacias', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar');
    const e = el(f);
    const otro = e.querySelector<HTMLElement>('[data-testid="tabla-Otro"]')!;
    [...otro.querySelectorAll('button')].find((b) => b.textContent!.includes('Agregar'))!.click();
    await esperar(f);
    boton(e, 'Guardar')!.click();
    await esperar(f);
    http.expectNone((r) => r.method === 'PUT');
    expect(otro.querySelector('[role="alert"]')!.textContent).toContain('vac');
  });

  it('finalizado_oculta_editar_y_permite_reabrir', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar', especifico({ finalizado: true }));
    const e = el(f);
    expect(e.textContent).toContain('Finalizado');
    expect(boton(e, 'Guardar')).toBeUndefined();
    expect(boton(e, 'Editar')).toBeUndefined();
    expect(boton(e, 'Finalizar')).toBeUndefined();
    boton(e, 'Reabrir')!.click();
    await esperar(f);
    http.expectNone((r) => r.method === 'POST');
    boton(e.querySelector<HTMLElement>('[role="dialog"]')!, 'Reabrir')!.click();
    await f.whenStable();
    http.expectOne((r) => r.method === 'POST' && r.url === `${base}/puestos/1/especifico/reabrir`).flush(null, { status: 204, statusText: 'No Content' });
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush(especifico({ finalizado: false }));
    await esperar(f);
    expect(boton(e, 'Editar')).toBeTruthy();
    expect(boton(e, 'Reabrir')).toBeUndefined();
  });

  it('finalizar_pide_confirmacion_y_muestra_el_409', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Ver detalle');
    const e = el(f);
    boton(e, 'Finalizar')!.click();
    await esperar(f);
    boton(e.querySelector<HTMLElement>('[role="dialog"]')!, 'Finalizar')!.click();
    await f.whenStable();
    http.expectOne((r) => r.method === 'POST' && r.url === `${base}/puestos/1/especifico/finalizar`)
      .flush({ mensaje: 'El manual ya est\u00e1 finalizado.' }, { status: 409, statusText: 'Conflict' });
    await esperar(f);
    expect(e.textContent).toContain('El manual ya est\u00e1 finalizado.');
  });

  it('con_solo_ver_no_hay_edicion', async () => {
    const f = await indice(PERMISOS.ver);
    expect(boton(el(f), 'Editar')).toBeUndefined();
    await detalle(f, 'Ver detalle');
    const e = el(f);
    for (const t of ['Editar', 'Guardar', 'Finalizar', 'Reabrir', 'Agregar', 'Cancelar']) expect(boton(e, t)).toBeUndefined();
    expect(e.querySelectorAll('button[aria-label="Subir"], button[aria-label="Quitar"]').length).toBe(0);
  });

  it('el_filtro_de_tabla_solo_oculta_y_bloquea_el_reorden', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar');
    const exp = el(f).querySelector<HTMLElement>('[data-testid="tabla-Experiencia"]')!;
    const q = exp.querySelector<HTMLInputElement>('input[type="search"]')!;
    q.value = 'B';
    q.dispatchEvent(new Event('input'));
    await esperar(f);
    expect(exp.querySelectorAll('input[data-testid="texto"]').length).toBe(1);
    expect(exp.querySelector<HTMLButtonElement>('button[aria-label="Subir"]')!.disabled).toBe(true);
    boton(el(f), 'Guardar')!.click();
    await f.whenStable();
    const put = http.expectOne((r) => r.method === 'PUT');
    const ids = (put.request.body.requisitos as { id: number; tipo: string }[]).filter((r) => r.tipo === 'Experiencia').map((r) => r.id);
    expect(ids).toEqual([6, 7]);
    put.flush(null, { status: 204, statusText: 'No Content' });
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush(especifico());
    await esperar(f);
  });

  it('inactivo_ya_guardado_se_muestra_y_no_se_ofrece_como_nuevo', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar', especifico({ requisitos: [linea(5, 'Academico', '', 4, 'Tecnico antiguo')] }));
    const sel = el(f).querySelector<HTMLSelectElement>('[data-testid="tabla-Academico"] select')!;
    const opciones = [...sel.options].map((o) => o.textContent!.trim());
    expect(opciones).toContain('Tecnico antiguo');
    expect(sel.options[sel.selectedIndex].textContent).toContain('Tecnico antiguo');
    const el2 = [...el(f).querySelectorAll<HTMLElement>('[data-testid="tabla-Academico"] button')].find((b) => b.textContent!.includes('Agregar'))!;
    el2.click();
    await esperar(f);
    const sels = el(f).querySelectorAll<HTMLSelectElement>('[data-testid="tabla-Academico"] select');
    expect([...sels[1].options].map((o) => o.textContent!.trim())).not.toContain('Tecnico antiguo');
  });

  it('indice_marca_finalizado_y_oculta_editar', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos: PERMISOS.gestionar }));
    const f = TestBed.createComponent(PuestosEspecificosComponent);
    f.componentRef.setInput('claseId', 7);
    await f.whenStable();
    http.expectOne(`${base}/clases/7/estructura`).flush({ plazasSinClase: 0, puestos: [fila({ plazaId: 1, manualFinalizado: true }), fila({ plazaId: 2, puesto: 'P-2 Profesional' })] });
    await esperar(f);
    const filas = [...el(f).querySelectorAll('tbody tr')];
    expect(filas[0].querySelector('[data-testid="manual-finalizado"]')).toBeTruthy();
    expect([...filas[0].querySelectorAll('button')].map((b) => b.textContent!.trim())).toEqual(['Ver detalle']);
    expect(filas[1].querySelector('[data-testid="manual-finalizado"]')).toBeNull();
    expect([...filas[1].querySelectorAll('button')].map((b) => b.textContent!.trim())).toEqual(['Ver detalle', 'Editar']);
  });

  it('guarda_con_un_grado_inactivo_ya_guardado', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar', especifico({ requisitos: [linea(5, 'Academico', 'Redes', 4, 'Tecnico antiguo')] }));
    boton(el(f), 'Guardar')!.click();
    await f.whenStable();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect(put.request.body.requisitos).toEqual([{ id: 5, tipo: 'Academico', gradoAcademicoId: 4, texto: 'Redes' }]);
    put.flush(null, { status: 204, statusText: 'No Content' });
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush(especifico());
    await esperar(f);
  });

  it('cancelar_descarta_los_cambios', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar');
    const e = el(f);
    e.querySelector<HTMLElement>('[data-testid="tabla-Capacitacion"]')!.querySelector<HTMLButtonElement>('button[aria-label="Quitar"]')!.click();
    const legal = e.querySelector<HTMLElement>('[data-testid="tabla-Legal"]')!;
    [...legal.querySelectorAll('button')].find((b) => b.textContent!.includes('Agregar'))!.click();
    await esperar(f);
    expect(e.querySelector('[data-testid="tabla-Capacitacion"] input[data-testid="texto"]')).toBeNull();
    boton(e, 'Cancelar')!.click();
    await esperar(f);
    http.expectNone((r) => r.method === 'PUT');
    expect(boton(e, 'Guardar')).toBeUndefined();
    expect(e.querySelector<HTMLInputElement>('[data-testid="tabla-Capacitacion"] input[data-testid="texto"]')!.value).toBe('Curso X');
    expect(legal.querySelectorAll('input[data-testid="texto"]').length).toBe(0);
  });

  it('un_catalogo_de_grados_caido_no_oculta_el_manual', async () => {
    const f = await indice(PERMISOS.gestionar);
    boton(el(f), 'Editar')!.click();
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush(especifico());
    http.expectOne(`${base}/catalogo-grados`).flush({ mensaje: 'x' }, { status: 500, statusText: 'Server Error' });
    await esperar(f);
    const e = el(f);
    expect(e.textContent).toContain('cat\u00e1logo de grados');
    expect(e.textContent).toContain('Licenciatura');
    expect(boton(e, 'Guardar')).toBeUndefined();
    expect(boton(e, 'Editar')).toBeUndefined();
    expect([...e.querySelectorAll<HTMLInputElement>('input[data-testid="texto"]')].every((i) => i.disabled)).toBe(true);
  });

  it('si_la_recarga_tras_guardar_falla_se_conservan_los_datos_y_se_avisa', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar');
    boton(el(f), 'Guardar')!.click();
    await f.whenStable();
    http.expectOne((r) => r.method === 'PUT').flush(null, { status: 204, statusText: 'No Content' });
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush({ mensaje: 'x' }, { status: 500, statusText: 'Server Error' });
    await esperar(f);
    const e = el(f);
    expect(e.querySelector('[role="alert"]')!.textContent).toContain('guard\u00f3 correctamente');
    expect([...e.querySelectorAll<HTMLInputElement>('input[data-testid="texto"]')].map((i) => i.value)).toContain('Curso X');
  });

  it('si_la_recarga_tras_guardar_falla_no_se_edita_hasta_reintentar', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Editar');
    boton(el(f), 'Guardar')!.click();
    await f.whenStable();
    http.expectOne((r) => r.method === 'PUT').flush(null, { status: 204, statusText: 'No Content' });
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush({ mensaje: 'x' }, { status: 500, statusText: 'Server Error' });
    await esperar(f);
    const e = el(f);
    // las lineas en pantalla pueden no tener id: un segundo guardado las duplicaria
    for (const t of ['Editar', 'Guardar', 'Finalizar', 'Reabrir']) expect(boton(e, t)).toBeUndefined();
    // un reintento que vuelve a fallar sigue bloqueando
    boton(e, 'Reintentar')!.click();
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush({ mensaje: 'x' }, { status: 500, statusText: 'Server Error' });
    await esperar(f);
    expect(boton(e, 'Editar')).toBeUndefined();
    expect(boton(e, 'Reintentar')).toBeTruthy();
    // el reintento exitoso devuelve las acciones
    boton(e, 'Reintentar')!.click();
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush(especifico());
    await esperar(f);
    expect(boton(e, 'Reintentar')).toBeUndefined();
    expect(boton(e, 'Editar')).toBeTruthy();
    expect(e.querySelector('[role="alert"]')).toBeNull();
  });

  it('finalizar_en_el_detalle_y_volver_refresca_el_indice', async () => {
    const f = await indice(PERMISOS.gestionar);
    await detalle(f, 'Ver detalle');
    const e = el(f);
    boton(e, 'Finalizar')!.click();
    await esperar(f);
    boton(e.querySelector<HTMLElement>('[role="dialog"]')!, 'Finalizar')!.click();
    await f.whenStable();
    http.expectOne((r) => r.method === 'POST' && r.url === `${base}/puestos/1/especifico/finalizar`).flush(null, { status: 204, statusText: 'No Content' });
    await f.whenStable();
    http.expectOne(`${base}/puestos/1/especifico`).flush(especifico({ finalizado: true }));
    await esperar(f);
    boton(e, 'Volver')!.click();
    await f.whenStable();
    http.expectOne(`${base}/clases/7/estructura`).flush({ ...estructura, puestos: [fila({ plazaId: 1, manualFinalizado: true }), estructura.puestos[1]] });
    await esperar(f);
    const filas = [...e.querySelectorAll('tbody tr')];
    expect(filas[0].querySelector('[data-testid="manual-finalizado"]')).toBeTruthy();
    expect([...filas[0].querySelectorAll('button')].map((b) => b.textContent!.trim())).toEqual(['Ver detalle']);
  });

  it('una_respuesta_vieja_no_pisa_el_detalle_cuando_cambia_el_puesto', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos: PERMISOS.ver }));
    const f = TestBed.createComponent(PuestoEspecificoDetalleComponent);
    f.componentRef.setInput('fila', fila({ plazaId: 1 }));
    await f.whenStable();
    const vieja = http.expectOne(`${base}/puestos/1/especifico`);
    http.expectOne(`${base}/catalogo-grados`).flush(grados);
    f.componentRef.setInput('fila', fila({ plazaId: 2, puesto: 'P-2 Profesional' }));
    await f.whenStable();
    http.expectOne(`${base}/puestos/2/especifico`).flush(especifico({ requisitos: [linea(9, 'Experiencia', 'NUEVA')] }));
    await esperar(f);
    vieja.flush(especifico({ requisitos: [linea(5, 'Experiencia', 'VIEJA')] }));
    await esperar(f);
    const valores = [...el(f).querySelectorAll<HTMLInputElement>('input[data-testid="texto"]')].map((i) => i.value);
    expect(valores).toEqual(['NUEVA']);
    expect(el(f).textContent).toContain('P-2 Profesional');
  });

  it('una_respuesta_vieja_no_pisa_el_indice_cuando_cambia_la_clase', async () => {
    TestBed.inject(SesionStore).entrar(jwt({ sub: 'u1', institucion_id: 'i1', role: ['rrhh'], permisos: PERMISOS.ver }));
    const f = TestBed.createComponent(PuestosEspecificosComponent);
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
    expect(el(f).textContent).not.toContain('P-1 Profesional');
  });
});
