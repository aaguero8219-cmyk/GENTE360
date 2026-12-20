import { inject } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { HorasExtraApi } from './horas-extra.api';
import { environment } from '@env/environment';
import { StepUpService } from '@shared/step-up/step-up.service';
import { ApiService } from './api';

const api = environment.apiBase;

describe('HorasExtraApi', () => {
  let http: HttpTestingController;
  let svc: HorasExtraApi;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      // El dialogo de step-up se prueba en step-up.service.spec; aqui la aprobacion pasa directo.
      { provide: StepUpService, useFactory: () => { const a = inject(ApiService); return { post: (r: string, b: unknown) => a.post(r, b) }; } }] });
    http = TestBed.inject(HttpTestingController);
    svc = TestBed.inject(HorasExtraApi);
  });
  afterEach(() => http.verify());

  it('Solicitar_hace_POST_con_persona_justificacion_y_lineas', async () => {
    const alta = { personaId: 5, justificacion: 'Cierre', lineas: [{ fecha: '2026-12-20', horas: 2.5 }] };
    const p = svc.solicitar(alta);
    const r = http.expectOne(`${api}/horas-extra`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual(alta);
    r.flush({ solicitud: { id: 1 }, lineas: [], cadena: [] });
    await p;
  });

  it('Estimar_hace_POST_a_estimar_con_persona_y_lineas', async () => {
    const lineas = [{ fecha: '2026-12-21', horas: 2 }];
    const p = svc.estimar(5, lineas);
    const r = http.expectOne(`${api}/horas-extra/estimar`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ personaId: 5, lineas });
    r.flush({ sinSalarioBase: false, lineas: [], totalHoras: 2, costoEstimadoTotal: 0 });
    await p;
  });

  it('Listar_con_y_sin_estado', async () => {
    const a = svc.listar();
    http.expectOne(`${api}/horas-extra`).flush([]);
    await a;
    const b = svc.listar('EnAprobacion');
    const r = http.expectOne(`${api}/horas-extra?estado=EnAprobacion`);
    expect(r.request.method).toBe('GET');
    r.flush([]);
    await b;
  });

  it('Detalle_Bandeja_y_Cancelar', async () => {
    const d = svc.detalle(7);
    http.expectOne(`${api}/horas-extra/7`).flush({});
    await d;
    const b = svc.bandeja(2, 10);
    http.expectOne(`${api}/horas-extra/bandeja?pagina=2&tamano=10`).flush({ items: [], total: 0 });
    await b;
    const c = svc.cancelar(7);
    const r = http.expectOne(`${api}/horas-extra/7/cancelar`);
    expect(r.request.method).toBe('POST');
    r.flush(null);
    await c;
  });

  it('Aprobar_y_Rechazar_con_motivo', async () => {
    const a = svc.aprobar(3);
    const ra = http.expectOne(`${api}/horas-extra/3/aprobar`);
    expect(ra.request.method).toBe('POST');
    ra.flush({});
    await a;
    const b = svc.rechazar(3, 'No procede');
    const rb = http.expectOne(`${api}/horas-extra/3/rechazar`);
    expect(rb.request.body).toEqual({ motivo: 'No procede' });
    rb.flush({});
    await b;
  });

  it('Reporte_GET_con_rango', async () => {
    const p = svc.resumen('2026-12-01', '2026-12-31');
    const r = http.expectOne(`${api}/horas-extra/reportes/resumen?desde=2026-12-01&hasta=2026-12-31`);
    expect(r.request.method).toBe('GET');
    r.flush({ porPersona: [], porUnidad: [] });
    await p;
  });

  it('Config_parametros_y_cadenas', async () => {
    const g = svc.parametros();
    http.expectOne(`${api}/horas-extra/config/parametros`).flush({});
    await g;
    const par = { divisorHoras: 240, factorOrdinaria: 1.5, factorFeriadoDescanso: 2, topeHorasDia: 12, tipoAprobacionId: 4 };
    const s = svc.guardarParametros(par);
    const rs = http.expectOne(`${api}/horas-extra/config/parametros`);
    expect(rs.request.method).toBe('PUT');
    expect(rs.request.body).toEqual(par);
    rs.flush(par);
    await s;
    const l = svc.cadenas();
    http.expectOne(`${api}/horas-extra/config/cadenas`).flush([]);
    await l;
    const c = svc.crearCadena({ nombre: 'Std', codigo: 'STD', activo: true });
    expect(http.expectOne(`${api}/horas-extra/config/cadenas`).request.method).toBe('POST');
    await Promise.resolve();
    const u = svc.actualizarCadena(4, { nombre: 'Std', codigo: 'STD', activo: false });
    expect(http.expectOne(`${api}/horas-extra/config/cadenas/4`).request.method).toBe('PUT');
    const pa = svc.guardarPasos(4, [{ orden: 1, aprobadorPersonaId: 10 }]);
    const rp = http.expectOne(`${api}/horas-extra/config/cadenas/4/pasos`);
    expect(rp.request.method).toBe('PUT');
    expect(rp.request.body).toEqual([{ orden: 1, aprobadorPersonaId: 10 }]);
    void c; void u; void pa;
  });
});
