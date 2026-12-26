import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CarreraReportesComponent } from './carrera-reportes.component';
import { environment } from '@env/environment';

describe('CarreraReportes', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('reporte_vigencia_a_fecha_de_corte', async () => {
    const f = TestBed.createComponent(CarreraReportesComponent);
    await f.whenStable();
    const host = f.nativeElement as HTMLElement;
    const inp = host.querySelector<HTMLInputElement>('#rv-fecha')!;
    inp.value = '2026-06-30';
    inp.dispatchEvent(new Event('input'));
    await f.whenStable();
    host.querySelector<HTMLFormElement>('form[name="vigencia"]')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne((x) => x.url.startsWith(`${environment.apiBase}/carrera/reportes/vigencia`));
    expect(r.request.url).toContain('fecha=2026-06-30');
    r.flush({ fecha: '2026-06-30', totalPuntos: 20, totalMonto: 50000, filas: [
      { reconocimientoId: 1, personaId: 7, persona: 'Ana Mora Rojas', unidadId: 1, unidad: 'TI', tipo: 'Capacitacion', puntos: 20, monto: 50000, rige: '2026-01-01', ultimoDiaPago: null, sinVencimiento: true }] });
    await new Promise((r2) => setTimeout(r2));
    await f.whenStable();
    f.detectChanges();
    expect(host.textContent).toContain('Ana Mora Rojas');
    expect(host.textContent).toContain('30/06/2026');
  });
});
