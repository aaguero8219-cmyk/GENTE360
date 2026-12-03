import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ConstanciasPersonaComponent } from './constancias-persona';
import { Autorizacion } from '@core/auth/autorizacion';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const fila = { id: 5, numero: 'CON-0001', codigo: 'ABCD-1234', tipo: 'Laboral', estado: 'Vigente', fechaEmision: '2026-12-01T00:00:00Z' };
const url = `${api}/personas/7/constancias`;

@Component({ imports: [ConstanciasPersonaComponent], template: '<g360-constancias-persona [personaId]="7" />' })
class Anfitrion {}

describe('ConstanciasPersona', () => {
  let http: HttpTestingController;
  const permiso = signal(true);
  beforeEach(() => {
    permiso.set(true);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Autorizacion, useValue: { tienePermiso: () => permiso() } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir(filas: object[] = [fila]) {
    const f = TestBed.createComponent(Anfitrion);
    await f.whenStable();
    http.expectOne(url).flush(filas);
    await tick(f);
    f.detectChanges();
    return f;
  }

  it('lista las constancias de la persona', async () => {
    const f = await abrir();
    const t = (f.nativeElement as HTMLElement).textContent!;
    expect(t).toContain('ABCD-1234');
    expect(t).toContain('Vigente');
  });

  it('emite por tipo y recarga', async () => {
    const f = await abrir([]);
    const el = f.nativeElement as HTMLElement;
    const sel = el.querySelector<HTMLSelectElement>('#tipo-constancia-rh')!;
    sel.value = 'Salarial';
    sel.dispatchEvent(new Event('change'));
    el.querySelector<HTMLButtonElement>('button[name=emitir]')!.click();
    await tick(f);
    const req = http.expectOne(r => r.method === 'POST' && r.url === url);
    expect(req.request.body).toEqual({ tipo: 'Salarial' });
    req.flush({ id: 6, numero: 'CON-0002', codigo: 'ZZZZ-9999', tipo: 'Salarial', fechaEmision: '2026-12-03' });
    await tick(f);
    http.expectOne(r => r.method === 'GET' && r.url === url).flush([fila]);
    await tick(f);
    f.detectChanges();
    expect(el.textContent).toContain('CON-0002');
    expect(el.textContent).toContain('ZZZZ-9999');
    expect(el.textContent).toContain('C\u00f3digo de verificaci\u00f3n: ZZZZ-9999');
  });

  it('anula con motivo', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    el.querySelector<HTMLButtonElement>('button[name=anular]')!.click();
    await tick(f);
    f.detectChanges();
    const ta = el.querySelector<HTMLTextAreaElement>('g360-motivo-form textarea')!;
    ta.value = 'Error de datos';
    ta.dispatchEvent(new Event('input'));
    await tick(f);
    const form = el.querySelector<HTMLFormElement>('g360-motivo-form form')!;
    form.dispatchEvent(new Event('submit'));
    await tick(f);
    const req = http.expectOne(r => r.method === 'POST' && r.url === `${url}/5/anular`);
    expect(req.request.body).toEqual({ motivo: 'Error de datos' });
    req.flush(null);
    await tick(f);
    http.expectOne(r => r.method === 'GET' && r.url === url).flush([{ ...fila, estado: 'Anulada' }]);
    await tick(f);
    f.detectChanges();
    expect(el.textContent).toContain('Anulada');
  });

  it('no renderiza ni consulta sin el permiso', async () => {
    permiso.set(false);
    const f = TestBed.createComponent(Anfitrion);
    await f.whenStable();
    f.detectChanges();
    http.expectNone(url);
    expect((f.nativeElement as HTMLElement).textContent!.trim()).toBe('');
  });
});
