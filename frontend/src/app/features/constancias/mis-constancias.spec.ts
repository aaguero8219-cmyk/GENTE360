import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { MisConstanciasComponent } from './mis-constancias';
import { AutoservicioApi } from '@core/api/autoservicio.api';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const fila = { id: 5, numero: 'CON-0001', codigo: 'ABCD-1234', tipo: 'Laboral', estado: 'Vigente', fechaEmision: '2026-12-01T00:00:00Z' };

describe('MisConstancias', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir(filas: object[] = [fila]) {
    const f = TestBed.createComponent(MisConstanciasComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/constancias`).flush(filas);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('lista con codigo y estado', async () => {
    const f = await abrir();
    const t = (f.nativeElement as HTMLElement).textContent!;
    expect(t).toContain('ABCD-1234');
    expect(t).toContain('Vigente');
  });

  it('emite por tipo y recarga', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    const sel = el.querySelector<HTMLSelectElement>('#tipo-constancia')!;
    sel.value = 'Salarial';
    sel.dispatchEvent(new Event('change'));
    el.querySelector<HTMLButtonElement>('button[name=emitir]')!.click();
    await tick(f);
    const req = http.expectOne(r => r.method === 'POST' && r.url === `${api}/me/constancias`);
    expect(req.request.body).toEqual({ tipo: 'Salarial' });
    req.flush({ id: 6, numero: 'CON-0002', codigo: 'ZZZZ-9999', tipo: 'Salarial', fechaEmision: '2026-12-03' });
    await tick(f);
    http.expectOne(r => r.method === 'GET' && r.url === `${api}/me/constancias`).flush([fila]);
    await tick(f);
    f.detectChanges();
    expect(el.textContent).toContain('ZZZZ-9999');
  });

  it('descarga el PDF', async () => {
    const f = await abrir();
    const spy = vi.spyOn(TestBed.inject(AutoservicioApi), 'descargarConstancia').mockResolvedValue();
    (f.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('button[name=descargar]')!.click();
    expect(spy).toHaveBeenCalledWith(5, 'constancia-CON-0001.pdf');
  });

  it('muestra aviso en 409', async () => {
    const f = TestBed.createComponent(MisConstanciasComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/constancias`).flush({}, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelector('.n-in')).toBeTruthy();
  });
});
