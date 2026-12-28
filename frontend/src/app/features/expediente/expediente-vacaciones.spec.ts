import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { ExpedienteComponent } from './expediente';
import { environment } from '@env/environment';
import { Autorizacion } from '@core/auth/autorizacion';
import { atenderDatosFamiliares } from './expediente.testing';

const api = environment.apiBase;
const base = `${api}/personas/7`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

const resumen = {
  persona: { id: 7, tipoIdentificacion: 'Cedula', numeroIdentificacion: '1-1234-5678', nombre: 'Luis', primerApellido: 'Rodriguez',
    estado: 'Activo', fechaIngreso: '2017-02-12', fechaBaseAntiguedad: '2017-02-12' },
  fecha: '2026-11-28', nombramientoVigente: null,
  antiguedad: { anios: 9, meses: 9, semanas: 2, dias: 1, diasTotales: 3600, diasNoComputables: 0 },
  atestados: { grados: 0, certificaciones: 0, capacitaciones: 0, experiencias: 0, idiomas: 0, total: 0, porEstado: {} },
  documentos: 0,
};
const sol = (id: number, estado: string) => ({ id, personaId: 7, fechaDesde: '2026-12-01', fechaHasta: '2026-12-03', diasHabiles: 3, estado, observacion: null });
const saldo = (extra: object = {}) => ({ periodos: [], totalDisponible: 9, reservado: 3, tienePrograma: true, solicitudes: [sol(5, 'Solicitada')], ...extra });

describe('Expediente: pestana Vacaciones', () => {
  let http: HttpTestingController;
  let permisos: string[];
  beforeEach(() => {
    permisos = ['expediente.editar', 'vacaciones.configurar'];
    TestBed.configureTestingModule({
      providers: [proveerStepUpDirecto(), provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: Autorizacion, useValue: { tienePermiso: (p: string) => permisos.includes(p) } },
        { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: '7' })).asObservable() } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { atenderDatosFamiliares(http); http.verify(); });

  const click = (el: HTMLElement, texto: string) =>
    [...el.querySelectorAll<HTMLElement>('button')].find(b => b.textContent?.includes(texto))!.click();
  function poner(el: HTMLElement, id: string, v: string) {
    const i = el.querySelector<HTMLInputElement | HTMLTextAreaElement>('#' + id)!;
    i.value = v;
    i.dispatchEvent(new Event('input'));
  }
  const pedidoSaldo = () => http.expectOne(r => r.url === `${base}/vacaciones/saldo`);

  async function abrir(s: object = saldo()) {
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${base}/expediente`).flush(resumen);
    await tick(f);
    const el = f.nativeElement as HTMLElement;
    click(el, 'Vacaciones');
    pedidoSaldo().flush(s);
    if (permisos.includes('vacaciones.configurar')) {
      http.expectOne(`${api}/vacaciones/config/programas`).flush([{ id: 2, nombre: 'Publico', activo: true, tramos: [] }]);
      http.expectOne(`${api}/vacaciones/config/personas/7/programa`).flush({ programaId: 2 });
    }
    await tick(f);
    if (permisos.includes('expediente.editar')) {
      http.expectOne(r => r.url.startsWith(`${api}/vacaciones/config/feriados`)).flush([]);
      await tick(f);
      f.detectChanges();
    }
    return { f, el };
  }

  it('Carga_el_saldo_y_lo_muestra', async () => {
    const { el } = await abrir();
    expect(el.textContent).toContain('Reservado');
    expect(el.querySelector('[data-saldo="disponible"]')!.textContent).toContain('9');
    expect(el.textContent).toContain('1 dic 2026');
  });

  it('Muestra_los_periodos_con_el_en_curso_proporcional', async () => {
    const { el } = await abrir(saldo({ periodos: [
      { anioOrdinal: 1, fechaInicio: '2025-01-01', fechaFin: '2025-12-31', cerrado: true, devengado: 12, consumido: 4, reintegrado: 0, disponible: 8 },
      { anioOrdinal: 2, fechaInicio: '2026-01-01', fechaFin: null, cerrado: false, devengado: 6, consumido: 0, reintegrado: 0, disponible: 6 }] }));
    const filas = [...el.querySelectorAll('#periodos tbody tr')];
    expect(filas.length).toBe(2);
    expect(filas[1].textContent).toContain('proporcional');
  });

  it('Sin_programa_lo_indica', async () => {
    const { el } = await abrir(saldo({ tienePrograma: false, periodos: [], totalDisponible: 0, reservado: 0, solicitudes: [] }));
    expect(el.textContent).toContain('sin programa');
  });

  it('Crear_solicitud_llama_la_API_y_refresca', async () => {
    const { f, el } = await abrir();
    const libres = [...el.querySelectorAll<HTMLButtonElement>('.cal-d:not(:disabled)')];
    libres[0].click(); libres[1].click(); libres[1].click(); // 1 dia completo + 1 medio dia
    await tick(f);
    el.querySelector<HTMLFormElement>('#form-vacaciones')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${base}/vacaciones`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ dias: [{ fecha: libres[0].dataset['fecha'], fraccion: 1 }, { fecha: libres[1].dataset['fecha'], fraccion: 0.5 }] });
    r.flush(sol(6, 'Solicitada'), { status: 201, statusText: 'Created' });
    await tick(f);
    pedidoSaldo().flush(saldo());
    await tick(f);
  });

  it('Rechazar_abre_el_motivo_y_envia_el_motivo', async () => {
    const { f, el } = await abrir();
    click(el, 'Rechazar');
    await tick(f);
    const ta = el.querySelector<HTMLTextAreaElement>('g360-motivo-form textarea')!;
    ta.value = 'Sin cobertura';
    ta.dispatchEvent(new Event('input'));
    await tick(f);
    el.querySelector<HTMLFormElement>('g360-motivo-form form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/vacaciones/5/rechazar`);
    expect(r.request.body).toEqual({ motivo: 'Sin cobertura' });
    r.flush(sol(5, 'Rechazada'));
    await tick(f);
    pedidoSaldo().flush(saldo({ solicitudes: [sol(5, 'Rechazada')] }));
    await tick(f);
  });

  it('Cancelar_llama_la_API', async () => {
    const { f, el } = await abrir();
    click(el, 'Cancelar');
    http.expectOne(`${api}/vacaciones/5/cancelar`).flush(sol(5, 'Cancelada'));
    await tick(f);
    pedidoSaldo().flush(saldo({ solicitudes: [] }));
    await tick(f);
  });

  it('RH_reintegra_dias_de_una_madre_aprobada', async () => {
    const madre = { ...sol(8, 'Aprobada'), tipo: 'Madre', dias: [{ fecha: '2026-12-01', fraccion: 1 }, { fecha: '2026-12-02', fraccion: 1 }] };
    const { f, el } = await abrir(saldo({ solicitudes: [madre] }));
    click(el, 'Reintegrar');
    await tick(f);
    f.detectChanges();
    const s1 = el.querySelector<HTMLSelectElement>('select[data-fecha="2026-12-02"]')!;
    expect(el.querySelectorAll('g360-reintegro-dias select').length).toBe(2);
    s1.value = '1';
    s1.dispatchEvent(new Event('change'));
    await tick(f);
    el.querySelector<HTMLFormElement>('g360-reintegro-dias form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${base}/vacaciones/8/reintegro`);
    expect(r.request.body).toEqual({ dias: [{ fecha: '2026-12-02', fraccion: 1 }] });
    r.flush({ ...sol(9, 'Solicitada'), tipo: 'Hija', boletaMadreId: 8 }, { status: 201, statusText: 'Created' });
    await tick(f);
    pedidoSaldo().flush(saldo({ solicitudes: [madre] }));
    await tick(f);
  });

  it('Sin_permiso_no_se_ven_selector_ni_formulario', async () => {
    permisos = [];
    const { el } = await abrir();
    expect(el.querySelector('#form-vacaciones')).toBeNull();
    expect(el.querySelector('#vac-programa')).toBeNull();
  });
});
