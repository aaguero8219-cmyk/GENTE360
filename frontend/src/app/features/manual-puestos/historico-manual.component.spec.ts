import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { HistoricoManualComponent } from './historico-manual.component';
import { environment } from '@env/environment';

const base = `${environment.apiBase}/manual-puestos`;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise((r) => setTimeout(r)); await f.whenStable(); };
const items = [
  { id: 1, numero: 1, fecha: '2026-11-01T00:00:00Z', usuario: 'Ana Mora', accion: 'Creaci\u00f3n' },
  { id: 2, numero: 2, fecha: '2026-12-01T00:00:00Z', usuario: 'Luis P\u00e9rez', accion: 'Modificaci\u00f3n' },
];

describe('HistoricoManual', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); vi.restoreAllMocks(); });

  async function abrir() {
    const f = TestBed.createComponent(HistoricoManualComponent);
    f.componentRef.setInput('claseId', 7);
    f.componentRef.setInput('codigoClase', 'PROF2');
    await f.whenStable();
    http.expectOne(`${base}/clases/7/historial`).flush({ items });
    await tick(f);
    return f;
  }
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

  it('lista_las_versiones_y_filtra_con_q', async () => {
    const f = await abrir();
    const t = el(f).textContent!;
    expect(t).toContain('v1'); expect(t).toContain('Ana Mora'); expect(t).toContain('Modificaci\u00f3n');
    const q = el(f).querySelector<HTMLInputElement>('#hm-q')!;
    q.value = 'Luis'; q.dispatchEvent(new Event('input'));
    el(f).querySelector<HTMLButtonElement>('button[name="filtrar"]')!.click();
    http.expectOne(`${base}/clases/7/historial?q=Luis`).flush({ items: [items[1]] });
    await tick(f);
    expect(el(f).textContent).not.toContain('v1');
  });

  it('abrir_una_version_muestra_solo_los_campos_modificados', async () => {
    const f = await abrir();
    el(f).querySelector<HTMLButtonElement>('button[name="ver-detalle"]')!.click();
    http.expectOne(`${base}/historial/1?claseId=7`).flush({
      numero: 1, cambios: [{ campo: 'Prop\u00f3sito', valorAnterior: 'A', valorNuevo: 'B' }],
    });
    await tick(f);
    const t = el(f).textContent!;
    expect(t).toContain('Prop\u00f3sito'); expect(t).toContain('Valor anterior'); expect(t).toContain('Valor nuevo');
  });

  it('descargar_pdf_hace_get_blob_y_dispara_la_descarga', async () => {
    const f = await abrir();
    const crear = vi.fn().mockReturnValue('blob:x'); const revocar = vi.fn();
    (URL as unknown as { createObjectURL: unknown }).createObjectURL = crear;
    (URL as unknown as { revokeObjectURL: unknown }).revokeObjectURL = revocar;
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    let nombre = '';
    vi.spyOn(HTMLAnchorElement.prototype, 'download', 'set').mockImplementation((v: string) => { nombre = v; });
    el(f).querySelector<HTMLButtonElement>('button[name="pdf"]')!.click();
    const r = http.expectOne(`${base}/historial/1/pdf?claseId=7`);
    expect(r.request.responseType).toBe('blob');
    r.flush(new Blob(['%PDF'], { type: 'application/pdf' }));
    await tick(f);
    expect(nombre).toBe('manual-puestos-PROF2-v1.pdf'); expect(crear).toHaveBeenCalled(); expect(click).toHaveBeenCalled();
  });
});
