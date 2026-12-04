import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaConstanciasOficialesComponent } from './bandeja-constancias-oficiales';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/constancias/oficiales`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const sol = { id: 7, personaId: 1, nombre: 'Juana Perez Mora', tipo: 'Laboral', estado: 'Solicitada', fechaSolicitud: '2026-12-01T00:00:00Z', tienePdfFirmado: false };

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

  it('muestra el nombre del funcionario en la bandeja', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Juana Perez Mora');
  });

  it('emitir abre la urlFirma, corta el opener y la fila pasa a EnFirma', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const ventana = { opener: 'x' } as unknown as Window;
    const abierta = vi.spyOn(window, 'open').mockReturnValue(ventana);
    el.querySelector<HTMLButtonElement>('button[name=emitir]')!.click();
    await tick(f);
    http.expectOne(r => r.method === 'POST' && r.url === `${base}/7/emitir`).flush({ urlFirma: 'https://rubrica.test/firmar/abc' });
    await tick(f);
    f.detectChanges();
    expect(abierta).toHaveBeenCalledWith('https://rubrica.test/firmar/abc', '_blank');
    expect(ventana.opener).toBeNull();
    expect(el.textContent).toContain('En firma');
    expect(el.querySelector('button[name=emitir]')).toBeNull();
    // Exito: NO se muestra el aviso de bloqueo.
    expect(el.querySelector('a[name=enlace-firma]')).toBeNull();
  });

  it('emitir con popup bloqueado (null) muestra la urlFirma como enlace', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    vi.spyOn(window, 'open').mockReturnValue(null);
    el.querySelector<HTMLButtonElement>('button[name=emitir]')!.click();
    await tick(f);
    http.expectOne(r => r.method === 'POST' && r.url === `${base}/7/emitir`).flush({ urlFirma: 'https://rubrica.test/firmar/abc' });
    await tick(f);
    f.detectChanges();
    const a = el.querySelector<HTMLAnchorElement>('a[name=enlace-firma]')!;
    expect(a).not.toBeNull();
    expect(a.getAttribute('href')).toBe('https://rubrica.test/firmar/abc');
    expect(a.getAttribute('rel')).toBe('noopener noreferrer');
    expect(el.textContent).toContain('En firma');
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
