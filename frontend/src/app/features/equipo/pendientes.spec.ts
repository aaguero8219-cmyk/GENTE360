import { TestBed } from '@angular/core/testing';
import { proveerStepUpDirecto } from '@shared/step-up/step-up.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { PendientesEquipoComponent } from './pendientes';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const pend = (tipo: string, id: number, nombre: string) => ({
  tipo, id, personaId: 9, personaNombre: nombre, unidadId: 3, resumen: `Resumen ${tipo}`, fechaCreacion: '2026-11-30T10:00:00Z',
});
const TRES = [pend('vacaciones', 1, 'Ana Mora'), pend('permiso', 2, 'Luis Soto'), pend('accion', 3, 'Eva Rojas')];
const URL_TIPO: Record<string, string> = { vacaciones: 'vacaciones/1', permiso: 'permisos/2', accion: 'acciones-personal/3' };

describe('PendientesEquipo', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [proveerStepUpDirecto(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;
  async function abrir(items = TRES) {
    const f = TestBed.createComponent(PendientesEquipoComponent);
    await f.whenStable();
    http.expectOne(r => r.url.startsWith(`${api}/equipo/pendientes`)).flush({ items, total: items.length, pagina: 1, tamano: 20 });
    await tick(f);
    f.detectChanges();
    return f;
  }
  const recargar = async (f: { whenStable(): Promise<unknown> }) => {
    await tick(f);
    http.expectOne(r => r.url.startsWith(`${api}/equipo/pendientes`)).flush({ items: [], total: 0, pagina: 1, tamano: 20 });
    await tick(f);
  };
  const fila = (f: { nativeElement: unknown }, i: number) => el(f).querySelectorAll('tbody tr')[i] as HTMLElement;

  it('Lista_los_pendientes_con_tipo_y_resumen', async () => {
    const f = await abrir();
    const t = el(f).textContent!;
    for (const x of ['Ana Mora', 'Luis Soto', 'Eva Rojas', 'Resumen vacaciones', 'Resumen permiso', 'Resumen accion']) expect(t).toContain(x);
    expect(fila(f, 0).textContent).toContain('Vacaciones');
    expect(fila(f, 1).textContent).toContain('Permiso');
    expect(fila(f, 2).textContent).toContain('Acci');
  });

  for (const [idx, tipo] of ['vacaciones', 'permiso', 'accion'].entries()) {
    it(`Aprobar_${tipo}_llama_al_api_del_tipo_y_recarga`, async () => {
      const f = await abrir();
      fila(f, idx).querySelector<HTMLButtonElement>('button[name="aprobar"]')!.click();
      const post = http.expectOne(`${api}/${URL_TIPO[tipo]}/aprobar`);
      expect(post.request.method).toBe('POST');
      post.flush({});
      await recargar(f);
    });

    it(`Rechazar_${tipo}_usa_motivo_y_el_rechazar_del_tipo`, async () => {
      const f = await abrir();
      fila(f, idx).querySelector<HTMLButtonElement>('button[name="rechazar"]')!.click();
      await tick(f);
      f.detectChanges();
      const ta = el(f).querySelector<HTMLTextAreaElement>('textarea')!;
      ta.value = 'No procede';
      ta.dispatchEvent(new Event('input'));
      await f.whenStable();
      el(f).querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
      const post = http.expectOne(`${api}/${URL_TIPO[tipo]}/rechazar`);
      expect(post.request.body).toEqual({ motivo: 'No procede' });
      post.flush({});
      await recargar(f);
    });
  }

  it('Error_409_se_muestra_por_item_y_no_recarga', async () => {
    const f = await abrir();
    fila(f, 0).querySelector<HTMLButtonElement>('button[name="aprobar"]')!.click();
    http.expectOne(`${api}/vacaciones/1/aprobar`).flush({ error: 'Ya fue resuelta.' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).querySelector('[role="alert"]')).not.toBeNull();
  });
});
