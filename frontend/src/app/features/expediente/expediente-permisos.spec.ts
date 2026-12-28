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
const saldos = [
  { tipoPermisoId: 1, nombre: 'Licencia sin goce', codigo: 'LSG', conGoce: false, unidad: 'Dias', tope: 30, consumido: 5, disponible: 25, tieneTope: true },
  { tipoPermisoId: 2, nombre: 'Cita medica', codigo: 'CM', conGoce: true, unidad: 'Horas', tope: null, consumido: 0, disponible: null, tieneTope: false },
];
const sol = (id: number, estado: string) => ({
  id, personaId: 7, tipoPermisoId: 1, fechaDesde: '2026-12-07', fechaHasta: '2026-12-11', fecha: null, horaInicio: null, horaFin: null,
  cantidad: 5, justificacion: null, estado, motivoResolucion: null, fechaCreacion: '2026-11-30T10:00:00Z',
});

describe('Expediente: pestana Permisos', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [proveerStepUpDirecto(), provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: Autorizacion, useValue: { tienePermiso: (p: string) => p === 'expediente.editar' } },
        { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: '7' })).asObservable() } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { atenderDatosFamiliares(http); http.verify(); });

  const click = (el: HTMLElement, texto: string) =>
    [...el.querySelectorAll<HTMLElement>('button')].find(b => b.textContent?.trim() === texto)!.click();

  async function abrir(solicitudes: object[] = [sol(5, 'Solicitada')]) {
    const f = TestBed.createComponent(ExpedienteComponent);
    await f.whenStable();
    http.expectOne(`${base}/expediente`).flush(resumen);
    await tick(f);
    const el = f.nativeElement as HTMLElement;
    click(el, 'Permisos');
    http.expectOne(r => r.url === `${base}/permisos/saldos`).flush(saldos);
    http.expectOne(`${base}/permisos`).flush(solicitudes);
    await tick(f);
    f.detectChanges();
    return { f, el };
  }

  it('Muestra_saldos_por_tipo_y_solicitudes', async () => {
    const { el } = await abrir();
    expect(el.textContent).toContain('Licencia sin goce');
    expect(el.querySelector('[data-saldo-tipo="1"]')!.textContent).toContain('25');
    expect(el.textContent).toContain('2026-12-07');
  });

  it('Cancelar_aparece_solo_en_estados_no_terminales', async () => {
    const { el } = await abrir([sol(1, 'Solicitada'), sol(2, 'Aprobada'), sol(3, 'Rechazada'), sol(4, 'Cancelada')]);
    expect(el.querySelectorAll('button[name="cancelar-permiso"]').length).toBe(2);
  });

  it('Cancelar_llama_al_API_y_recarga', async () => {
    const { f, el } = await abrir();
    el.querySelector<HTMLElement>('button[name="cancelar-permiso"]')!.click();
    const r = http.expectOne(`${base}/permisos/5/cancelar`);
    expect(r.request.method).toBe('POST');
    r.flush(sol(5, 'Cancelada'));
    await tick(f);
    http.expectOne(r2 => r2.url === `${base}/permisos/saldos`).flush(saldos);
    http.expectOne(`${base}/permisos`).flush([]);
    await tick(f);
  });

  it('Crea_una_solicitud_en_dias', async () => {
    const { f, el } = await abrir([]);
    const poner = (id: string, v: string) => {
      const i = el.querySelector<HTMLInputElement>('#' + id)!;
      i.value = v;
      i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
    };
    poner('perm-tipo', '1');
    f.detectChanges();
    await f.whenStable();
    poner('perm-desde', '2026-12-14');
    poner('perm-hasta', '2026-12-15');
    el.querySelector<HTMLFormElement>('#form-permisos')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${base}/permisos`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ tipoPermisoId: 1, fechaDesde: '2026-12-14', fechaHasta: '2026-12-15' });
    r.flush(sol(9, 'Solicitada'));
    await tick(f);
    http.expectOne(r2 => r2.url === `${base}/permisos/saldos`).flush(saldos);
    http.expectOne(`${base}/permisos`).flush([]);
    await tick(f);
  });
});
