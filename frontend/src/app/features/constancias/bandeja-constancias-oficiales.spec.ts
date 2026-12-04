import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaConstanciasOficialesComponent } from './bandeja-constancias-oficiales';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/constancias/oficiales`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const sol = { id: 7, personaId: 1, tipo: 'Laboral', estado: 'Solicitada', fechaSolicitud: '2026-12-01T00:00:00Z', tienePdfFirmado: false };

describe('BandejaConstanciasOficiales', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); vi.restoreAllMocks(); });

  async function abrir() {
    const f = TestBed.createComponent(BandejaConstanciasOficialesComponent);
    await f.whenStable();
    http.expectOne(`${base}/bandeja`).flush([sol]);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('emitir abre la urlFirma y la fila pasa a EnFirma', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const abierta = vi.spyOn(window, 'open').mockReturnValue(null);
    el.querySelector<HTMLButtonElement>('button[name=emitir]')!.click();
    await tick(f);
    http.expectOne(r => r.method === 'POST' && r.url === `${base}/7/emitir`).flush({ urlFirma: 'https://rubrica.test/firmar/abc' });
    await tick(f);
    f.detectChanges();
    expect(abierta).toHaveBeenCalledWith('https://rubrica.test/firmar/abc', '_blank', 'noopener');
    expect(el.textContent).toContain('En firma');
    expect(el.querySelector('button[name=emitir]')).toBeNull();
  });

  it('rechaza con motivo y retira la fila', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    el.querySelector<HTMLButtonElement>('button[name=rechazar]')!.click();
    f.detectChanges();
    const ta = el.querySelector<HTMLTextAreaElement>('#motivo-rechazo')!;
    ta.value = 'Datos incompletos';
    ta.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>('button[name=confirmar-rechazo]')!.click();
    await tick(f);
    const req = http.expectOne(r => r.method === 'POST' && r.url === `${base}/7/rechazar`);
    expect(req.request.body).toEqual({ motivo: 'Datos incompletos' });
    req.flush({ ...sol, estado: 'Rechazada' });
    await tick(f);
    f.detectChanges();
    expect(el.querySelector('button[name=emitir]')).toBeNull();
  });
});
