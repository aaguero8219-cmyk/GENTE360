import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BandejaAtestadosComponent } from './bandeja-atestados';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

const item = (id: number, tipo = 'idioma') => ({
  tipo, id, personaId: 7, personaNombre: 'Ana Mora', titulo: 'Ingles ' + id, estado: 'Pendiente', enRevisionPor: null,
  fechaCreacion: '2026-11-30T10:00:00Z',
});

describe('BandejaAtestados', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir(items = [item(1)], total = items.length) {
    const f = TestBed.createComponent(BandejaAtestadosComponent);
    await f.whenStable();
    const req = http.expectOne(r => r.url.startsWith(`${api}/atestados/bandeja`));
    expect(req.request.method).toBe('GET');
    req.flush({ items, total });
    await tick(f);
    f.detectChanges();
    return f;
  }
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  const boton = (f: { nativeElement: unknown }, nombre: string) => el(f).querySelector<HTMLButtonElement>(`button[name="${nombre}"]`)!;

  it('Bandeja_lista_los_pendientes', async () => {
    const f = await abrir();
    expect(el(f).textContent).toContain('Ana Mora');
    expect(el(f).textContent).toContain('Ingles 1');
  });

  it('Bandeja_pagina_con_siguiente', async () => {
    const f = await abrir([item(1)], 45);
    el(f).querySelector<HTMLButtonElement>('#siguiente')!.click();
    const req = http.expectOne(r => r.url.startsWith(`${api}/atestados/bandeja`));
    expect(req.request.url).toContain('pagina=2');
    req.flush({ items: [item(21)], total: 45 });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('Ingles 21');
  });

  it('Tomar_envia_post_a_la_ruta_plural_y_recarga', async () => {
    const f = await abrir([item(5, 'certificacion')]);
    boton(f, 'tomar').click();
    const post = http.expectOne(`${api}/personas/7/atestados/certificaciones/5/tomar`);
    expect(post.request.method).toBe('POST');
    post.flush({});
    await tick(f);
    http.expectOne(r => r.url.startsWith(`${api}/atestados/bandeja`)).flush({ items: [], total: 0 });
    await tick(f);
  });

  it('Rechazar_pide_motivo_y_lo_envia', async () => {
    const f = await abrir();
    boton(f, 'rechazar').click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'Documento ilegible';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/personas/7/atestados/idiomas/1/rechazar`);
    expect(post.request.body).toEqual({ motivo: 'Documento ilegible' });
    post.flush({});
    await tick(f);
    http.expectOne(r => r.url.startsWith(`${api}/atestados/bandeja`)).flush({ items: [], total: 0 });
    await tick(f);
  });

  it('Motivo_arranca_limpio_al_cambiar_de_fila', async () => {
    const f = await abrir([item(1), item(2)]);
    const botones = el(f).querySelectorAll<HTMLButtonElement>('button[name="rechazar"]');
    botones[0].click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'borrador';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    botones[1].click();
    await tick(f);
    f.detectChanges();
    await tick(f);
    expect(el(f).querySelector<HTMLTextAreaElement>('textarea')!.value).toBe('');
  });

  it('Subsanar_usa_la_ruta_subsanacion', async () => {
    const f = await abrir();
    boton(f, 'subsanar').click();
    await tick(f);
    f.detectChanges();
    const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
    ta.value = 'Falta constancia';
    ta.dispatchEvent(new Event('input'));
    await f.whenStable();
    el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const post = http.expectOne(`${api}/personas/7/atestados/idiomas/1/subsanacion`);
    expect(post.request.body).toEqual({ motivo: 'Falta constancia' });
    post.flush({});
    await tick(f);
    http.expectOne(r => r.url.startsWith(`${api}/atestados/bandeja`)).flush({ items: [], total: 0 });
    await tick(f);
  });

  it('Bandeja_muestra_mensaje_sin_permiso_en_403', async () => {
    const f = TestBed.createComponent(BandejaAtestadosComponent);
    await f.whenStable();
    http.expectOne(r => r.url.startsWith(`${api}/atestados/bandeja`)).flush({}, { status: 403, statusText: 'Forbidden' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('No tiene permiso');
  });
});
