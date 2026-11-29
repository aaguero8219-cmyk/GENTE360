import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { SeguridadComponent } from './seguridad';
import { environment } from '@env/environment';

const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

describe('Seguridad', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('Seguridad_pide_bitacora_y_renderiza_filas', async () => {
    const f = TestBed.createComponent(SeguridadComponent);
    await f.whenStable();
    const req = http.expectOne(r => r.url.startsWith(`${environment.apiBase}/bitacora`));
    expect(req.request.method).toBe('GET');
    req.flush({
      total: 1,
      items: [{ usuarioId: 7, accion: 'parametrizacion_marca', entidad: 'institucion', entidadId: '3',
        valorAnterior: null, valorNuevo: '{}', fecha: '2026-11-28T10:00:00Z' }],
    });
    await tick(f);
    f.detectChanges();
    const txt = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(txt).toContain('parametrizacion_marca');
    expect(txt).toContain('institucion');
    expect(txt).not.toContain('Pr\u00f3ximamente');
  });

  it('Seguridad_muestra_mensaje_claro_sin_permiso', async () => {
    const f = TestBed.createComponent(SeguridadComponent);
    await f.whenStable();
    http.expectOne(r => r.url.startsWith(`${environment.apiBase}/bitacora`))
      .flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    f.detectChanges();
    const txt = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(txt).toContain('No tiene permiso');
  });
});
