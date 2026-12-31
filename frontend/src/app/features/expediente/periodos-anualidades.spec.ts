import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Autorizacion } from '@core/auth/autorizacion';
import { Periodos, RegistroAnualidad } from '@core/api/periodos.api';
import { MovimientosPersonaComponent } from './movimientos-persona';
import { PeriodosAnualidadesComponent } from './periodos-anualidades';

const per = (anioOrdinal: number, disponible: number, cerrado = true) =>
  ({ anioOrdinal, fechaInicio: `${2019 + anioOrdinal}-01-01`, fechaFin: cerrado ? `${2019 + anioOrdinal}-12-31` : null, cerrado, devengado: 10, consumido: 10 - disponible, reintegrado: 0, disponible });
const reg = (x: Partial<RegistroAnualidad>): RegistroAnualidad => ({
  id: 5, origen: 'OtraInstitucion', entidad: 'Municipalidad A', primerAnio: null, ultimoAnio: null, desde: '2015-01-01', hasta: '2016-12-31', cantidad: 2,
  rige: '2020-01-01', resolucion: 'TH-1', documentoId: null, observacion: null, estado: 'Registrado', traslapaServicio: false, puedeResolver: true,
  fechaCreacion: '2020-01-01T00:00:00Z', fechaResolucion: null, motivoResolucion: null, ...x,
});
const DATOS: Periodos = {
  corte: '2022-06-01', vacaciones: { tienePrograma: true, totalDisponible: 7, vigentes: [per(3, 4, false), per(2, 3)], agotados: [per(1, 0)] },
  institucion: {
    nombre: 'IFAM', fechaIngreso: '2020-01-01', cumplidas: 2, reconocidas: 1, anios: [
      { numero: 1, desde: '2020-01-01', hasta: '2020-12-31', situacion: 'Reconocida', reconocimientoId: 1, resolucion: 'TH-0', rige: '2021-01-01' },
      { numero: 2, desde: '2021-01-01', hasta: '2021-12-31', situacion: 'SinReconocer', reconocimientoId: null, resolucion: null, rige: null },
      { numero: 3, desde: '2022-01-01', hasta: '2022-12-31', situacion: 'EnCurso', reconocimientoId: null, resolucion: null, rige: null }],
  },
  reconocidasOtras: 0, registros: [reg({})],
};

const espera = async (f: ComponentFixture<unknown>) => { await new Promise(r => setTimeout(r)); f.detectChanges(); };

function preparar(permisos: string[] = []) {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } }],
  });
  return TestBed.inject(HttpTestingController);
}

describe('periodos y anualidades del expediente', () => {
  async function crear(permisos: string[] = [], persona: number | null = 7, compacto = false, situacion = 'SinAnualidades') {
    const http = preparar(permisos);
    const f = TestBed.createComponent(PeriodosAnualidadesComponent);
    f.componentRef.setInput('persona', persona);
    f.componentRef.setInput('compacto', compacto);
    f.detectChanges();
    http.expectOne(r => r.url.endsWith(persona === null ? '/me/periodos' : `/personas/${persona}/periodos`)).flush(DATOS);
    await espera(f);
    const pago = http.match(r => r.url.endsWith('/anualidades/pago'));
    pago.forEach(r => r.flush({ situacion, aprobadas: 3, enPlanilla: null, desde: null }));
    await espera(f);
    return { f, http, el: f.nativeElement as HTMLElement, pagos: pago.length };
  }
  const boton = (el: HTMLElement, n: string) => el.querySelector<HTMLButtonElement>(`button[name="${n}"]`);

  it('muestra los periodos vigentes en orden y resume los ya disfrutados', async () => {
    const { el, http } = await crear([], 7, true);
    expect([...el.querySelectorAll('[data-periodo-vac]')].map(x => x.getAttribute('data-periodo-vac'))).toEqual(['2', '3']);
    expect(el.textContent).toContain('1 per\u00edodo ya disfrutado');
    expect(boton(el, 'ver-actuales')).toBeNull();
    http.verify();
  });

  it('separa las anualidades de la institucion de las reconocidas de otras', async () => {
    const { f, el } = await crear();
    expect(el.querySelector('[data-cumplidas]')!.textContent).toBe('2');
    expect([...el.querySelectorAll('[data-anio] .badge')].map(x => x.textContent)).toEqual(['Reconocida', 'Cumplido, sin reconocer', 'En curso']);
    boton(el, 'ver-reconocidos')!.click();
    await espera(f);
    expect(el.querySelector('[data-registro="5"]')!.textContent).toContain('Municipalidad A');
    expect(boton(el, 'registrar-anualidad')).toBeNull();
  });

  it('registra un periodo externo solo con los datos completos', async () => {
    const { f, el, http } = await crear(['anualidades.gestionar']);
    boton(el, 'ver-reconocidos')!.click();
    await espera(f);
    boton(el, 'registrar-anualidad')!.click();
    http.expectOne(r => r.url.endsWith('/personas/7/documentos')).flush([]);
    await espera(f);
    const form = el.querySelector<HTMLFormElement>('form[name="alta-anualidad"]')!;
    const poner = (id: string, v: string) => { const i = el.querySelector<HTMLInputElement>('#' + id)!; i.value = v; i.dispatchEvent(new Event('input')); };
    form.dispatchEvent(new Event('submit'));
    await espera(f);
    expect(el.textContent).toContain('Complete los campos obligatorios.');
    poner('an-entidad', 'CCSS'); poner('an-desde', '2010-01-01'); poner('an-hasta', '2010-12-31'); poner('an-cantidad', '1'); poner('an-rige', '2020-02-01'); poner('an-resolucion', 'TH-9');
    form.dispatchEvent(new Event('submit'));
    const r = http.expectOne(x => x.method === 'POST' && x.url.endsWith('/personas/7/anualidades'));
    expect(r.request.body).toMatchObject({ origen: 'OtraInstitucion', entidad: 'CCSS', desde: '2010-01-01', hasta: '2010-12-31', cantidad: 1, rige: '2020-02-01', resolucion: 'TH-9' });
    r.flush({ id: 9 });
    await espera(f);
    http.expectOne(x => x.url.endsWith('/personas/7/periodos')).flush(DATOS);
    await espera(f);
    expect(el.querySelector('form[name="alta-anualidad"]')).toBeNull();
    expect(el.textContent).toContain('Falta que otra persona autorizada lo apruebe');
  });

  it('aprueba quien puede resolver y muestra el conflicto del servidor', async () => {
    const { f, el, http } = await crear();
    boton(el, 'ver-reconocidos')!.click();
    await espera(f);
    boton(el, 'aprobar')!.click();
    http.expectOne(x => x.url.endsWith('/personas/7/anualidades/5/aprobar')).flush({ error: 'El registro ya fue resuelto.' }, { status: 409, statusText: 'Conflict' });
    await espera(f);
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('El registro ya fue resuelto.');
  });

  it('avisa lo que falta por enviar a planillas y lo envia', async () => {
    const { f, el, http } = await crear(['anualidades.aprobar'], 7, false, 'PorEnviar');
    expect(el.querySelector('[data-pago]')!.textContent).toContain('Aprobadas: 3');
    boton(el, 'enviar-pago')!.click();
    http.expectOne(x => x.method === 'POST' && x.url.endsWith('/personas/7/anualidades/pago')).flush({ situacion: 'PorRevisar', aprobadas: 3, enPlanilla: null, desde: null });
    await espera(f);
    http.expectOne(x => x.url.endsWith('/personas/7/periodos')).flush(DATOS);
    await espera(f);
    http.expectOne(x => x.method === 'GET' && x.url.endsWith('/anualidades/pago')).flush({ situacion: 'PorRevisar', aprobadas: 3, enPlanilla: null, desde: null });
    await espera(f);
    expect(boton(el, 'enviar-pago')).toBeNull();
    expect(el.querySelector('[data-pago]')!.textContent).toContain('Por revisar');
  });

  it('la situacion del pago solo la pide quien gestiona o aprueba', async () => {
    expect((await crear()).pagos).toBe(0);
    TestBed.resetTestingModule();
    expect((await crear(['anualidades.gestionar'], 7, true)).pagos).toBe(0);
    TestBed.resetTestingModule();
    expect((await crear(['anualidades.gestionar'])).pagos).toBe(1);
  });

  it('en lo propio solo consulta', async () => {
    const { f, el } = await crear(['anualidades.gestionar', 'anualidades.aprobar'], null);
    boton(el, 'ver-reconocidos')!.click();
    await espera(f);
    expect(boton(el, 'registrar-anualidad')).toBeNull();
    expect(boton(el, 'aprobar')).toBeNull();
  });
});

describe('historial de movimientos', () => {
  const mov = (tipo: string, fecha: string) => ({ tipo, tipoTexto: tipo, fecha, descripcion: 'M ' + fecha, detalle: null, desde: fecha, hasta: null, cantidad: null, unidad: null, estado: 'Aprobada', referencia: null });
  const RESP = { conteos: [{ tipo: 'Vacaciones', texto: 'Vacaciones', cantidad: 2 }, { tipo: 'Permiso', texto: 'Permisos y licencias', cantidad: 1 }], movimientos: [mov('Vacaciones', '2022-07-04')] };

  async function crear(persona: number | null = 7) {
    const http = preparar();
    const f = TestBed.createComponent(MovimientosPersonaComponent);
    f.componentRef.setInput('persona', persona);
    f.detectChanges();
    http.expectOne(r => r.url.endsWith(persona === null ? '/me/movimientos' : '/personas/7/movimientos')).flush(RESP);
    await espera(f);
    return { f, http, el: f.nativeElement as HTMLElement };
  }

  it('filtra por tipo y exporta exactamente lo filtrado', async () => {
    const { f, http, el } = await crear();
    expect(el.querySelectorAll('[data-movimiento]').length).toBe(1);
    expect(el.textContent).toContain('Todos (3)');
    const s = el.querySelector<HTMLSelectElement>('#mv-tipo')!;
    s.value = 'Permiso'; s.dispatchEvent(new Event('change'));
    http.expectOne(r => r.url.endsWith('/personas/7/movimientos?tipo=Permiso')).flush({ ...RESP, movimientos: [] });
    await espera(f);
    expect(el.textContent).toContain('Sin movimientos con el filtro elegido.');
    el.querySelector<HTMLButtonElement>('button[name="exportar-pdf"]')!.click();
    http.expectOne(r => r.url.endsWith('/personas/7/movimientos.pdf?tipo=Permiso')).flush(new Blob(), { status: 500, statusText: 'x' });
    await espera(f);
    expect(el.textContent).toContain('No se pudo exportar el historial.');
  });

  it('una respuesta atrasada no pisa el filtro actual', async () => {
    const { f, http, el } = await crear(null);
    const s = el.querySelector<HTMLSelectElement>('#mv-tipo')!;
    s.value = 'Permiso'; s.dispatchEvent(new Event('change'));
    s.value = 'Vacaciones'; s.dispatchEvent(new Event('change'));
    const lenta = http.expectOne(r => r.url.endsWith('?tipo=Permiso'));
    http.expectOne(r => r.url.endsWith('?tipo=Vacaciones')).flush(RESP);
    lenta.flush({ ...RESP, movimientos: [] });
    await espera(f);
    expect(el.querySelectorAll('[data-movimiento]').length).toBe(1);
  });
});
