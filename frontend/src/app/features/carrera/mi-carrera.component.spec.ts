import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MiCarreraComponent } from './mi-carrera.component';
import { environment } from '@env/environment';

describe('MiCarrera', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('mi_carrera_muestra_puntos_vigentes_monto_proximo_vencimiento_y_saldo_horas', async () => {
    const f = TestBed.createComponent(MiCarreraComponent);
    await f.whenStable();
    http.expectOne(`${environment.apiBase}/me/carrera`).flush({
      personaId: 7, puntosVigentes: 12.5, montoReferenciaMensual: 31250, proximoVencimiento: '2027-03-31',
      saldoHoras: [{ modalidad: 'Capacitacion', horasRecibidas: 40, horasUsadas: 10, horasDisponibles: 30, horasPerdidas: 0 }],
      lineaTiempo: [{ id: 1, tipo: 'Capacitacion', origen: 'Atestado', puntos: 12.5, monto: 31250, rige: '2026-04-01', ultimoDiaPago: '2027-03-31',
        estado: 'Vigente', sinVencimiento: false, sinVencimientoEnRevision: false, causaCierre: null }],
    });
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    f.detectChanges();
    const q = (id: string) => (f.nativeElement as HTMLElement).querySelector(id)?.textContent ?? '';
    expect(q('#mc-puntos')).toContain('12,5');
    expect(q('#mc-monto')).toContain('31');
    expect(q('#mc-venc')).toBe('31/03/2027');
    const t = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(t).toContain('Saldo de horas');
    expect(t).toContain('Capacitacion');
  });
});
