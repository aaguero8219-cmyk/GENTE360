import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ReclutamientoApi } from './reclutamiento.api';
import { environment } from '@env/environment';

const api = environment.apiBase;

describe('ReclutamientoApi', () => {
  let http: HttpTestingController;
  let svc: ReclutamientoApi;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    svc = TestBed.inject(ReclutamientoApi);
  });
  afterEach(() => http.verify());

  it('Selecciones_filtra_por_estado', async () => {
    const p = svc.selecciones('Pendiente');
    const r = http.expectOne(`${api}/reclutamiento/selecciones?estado=Pendiente`);
    expect(r.request.method).toBe('GET');
    r.flush([]);
    await p;
  });

  it('Selecciones_sin_filtro_no_manda_query', async () => {
    const p = svc.selecciones();
    http.expectOne(`${api}/reclutamiento/selecciones`).flush([]);
    await p;
  });

  it('Detalle_y_sincronizar_usan_el_concurso', async () => {
    const p = svc.detalle('C-1');
    http.expectOne(`${api}/reclutamiento/selecciones/C-1`).flush({});
    await p;
    const q = svc.sincronizar('C-1');
    const r = http.expectOne(`${api}/reclutamiento/selecciones/C-1/sincronizar`);
    expect(r.request.method).toBe('POST');
    r.flush({});
    await q;
  });

  it('RegistrarIngreso_hace_POST_con_el_cuerpo', async () => {
    const p = svc.registrarIngreso('C-1', { estado: 'nombrado', fechaIngreso: '2027-01-15' });
    const r = http.expectOne(`${api}/reclutamiento/selecciones/C-1/ingreso`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body).toEqual({ estado: 'nombrado', fechaIngreso: '2027-01-15' });
    r.flush({ yaConfirmado: false, seleccion: {} });
    await p;
  });

  it('Estado_y_sincronizar_catalogos_usan_la_ruta_de_integracion', async () => {
    const p = svc.estado();
    http.expectOne(`${api}/integracion/reclutamiento/estado`).flush({ habilitado: false });
    await p;
    const q = svc.sincronizarCatalogos();
    const r = http.expectOne(`${api}/integracion/reclutamiento/sincronizar`);
    expect(r.request.method).toBe('POST');
    r.flush({});
    await q;
  });
});
