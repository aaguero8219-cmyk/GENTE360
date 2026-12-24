import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AsistenciaApi } from './asistencia.api';
import { environment } from '@env/environment';

const api = environment.apiBase;

describe('AsistenciaApi', () => {
  let http: HttpTestingController;
  let svc: AsistenciaApi;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    svc = TestBed.inject(AsistenciaApi);
  });
  afterEach(() => http.verify());

  it('Marca_envia_ubicacion_cuando_se_provee', async () => {
    const p = svc.marcar('Entrada', 'Movil', { latitud: 9.93, longitud: -84.08, exactitudMetros: 10 });
    const r = http.expectOne(`${api}/me/asistencia/marcas`);
    expect(r.request.body).toEqual({ tipo: 'Entrada', origen: 'Movil', latitud: 9.93, longitud: -84.08, exactitudMetros: 10 });
    r.flush({ id: 1 });
    await p;
  });

  it('Marca_hace_POST_a_marcas_con_tipo_y_origen', async () => {
    const p = svc.marcar('Entrada', 'Web');
    const r = http.expectOne(`${api}/me/asistencia/marcas`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ tipo: 'Entrada', origen: 'Web' });
    r.flush({ id: 1 });
    await p;
  });

  it('MiAsistencia_pide_el_rango_desde_hasta', async () => {
    const p = svc.miAsistencia('2026-12-01', '2026-12-31');
    const r = http.expectOne(`${api}/me/asistencia?desde=2026-12-01&hasta=2026-12-31`);
    expect(r.request.method).toBe('GET');
    r.flush({ dias: [], marcas: [] });
    await p;
  });

  it('CrearSolicitud_hace_POST_a_solicitudes', async () => {
    const alta = { tipo: 'CorreccionMarca' as const, fecha: '2026-12-02', horaEntradaPropuesta: '08:00', motivo: 'Olvid\u00e9 marcar' };
    const p = svc.crearSolicitud(alta);
    const r = http.expectOne(`${api}/me/asistencia/solicitudes`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual(alta);
    r.flush({ id: 5 });
    await p;
  });

  it('MisSolicitudes_hace_GET_y_Cancelar_POST', async () => {
    const p = svc.misSolicitudes();
    const r = http.expectOne(`${api}/me/asistencia/solicitudes`);
    expect(r.request.method).toBe('GET');
    r.flush([]);
    await p;
    const c = svc.cancelarSolicitud(9);
    const rc = http.expectOne(`${api}/me/asistencia/solicitudes/9/cancelar`);
    expect(rc.request.method).toBe('POST');
    rc.flush({ id: 9 });
    await c;
  });
});
