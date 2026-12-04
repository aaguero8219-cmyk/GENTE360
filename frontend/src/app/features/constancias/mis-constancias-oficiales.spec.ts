import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MisConstanciasOficialesComponent } from './mis-constancias-oficiales';
import { environment } from '@env/environment';

const api = environment.apiBase;
const url = `${api}/me/constancias/oficiales`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const sol = { id: 7, personaId: 1, tipo: 'Laboral', estado: 'EnFirma', fechaSolicitud: '2026-12-01T00:00:00Z', tienePdfFirmado: false };

describe('MisConstanciasOficiales', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir(filas: object[] = [sol]) {
    const f = TestBed.createComponent(MisConstanciasOficialesComponent);
    await f.whenStable();
    http.expectOne(url).flush(filas);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('muestra el estado de las solicitudes y solo ofrece descarga si hay PDF firmado', async () => {
    const f = await abrir([sol, { ...sol, id: 8, estado: 'Firmada', tienePdfFirmado: true }]);
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('En firma');
    expect(el.textContent).toContain('Firmada');
    expect(el.querySelectorAll('button[name=descargar]').length).toBe(1);
  });

  it('solicita por tipo y recarga', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    const sel = el.querySelector<HTMLSelectElement>('#tipo-oficial')!;
    sel.value = 'Salarial';
    sel.dispatchEvent(new Event('change'));
    el.querySelector<HTMLButtonElement>('button[name=solicitar]')!.click();
    await tick(f);
    const req = http.expectOne(r => r.method === 'POST' && r.url === url);
    expect(req.request.body).toEqual({ tipo: 'Salarial' });
    req.flush({ ...sol, estado: 'Solicitada', tipo: 'Salarial' });
    await tick(f);
    http.expectOne(r => r.method === 'GET' && r.url === url).flush([{ ...sol, estado: 'Solicitada', tipo: 'Salarial' }]);
    await tick(f);
    f.detectChanges();
    expect(el.textContent).toContain('Solicitada');
  });
});
