import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Autorizacion } from '@core/auth/autorizacion';
import { DocumentosIngresoComponent } from './documentos-ingreso';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };

const RESPUESTA = {
  checklist: [
    { tipo: 'hoja_delincuencia', estado: 'vigente' },
    { tipo: 'dictamen_medico', estado: 'vencido' },
    { tipo: 'juramentacion', estado: 'pendiente' },
    { tipo: 'declaracion_no_parentesco', estado: 'pendiente' },
    { tipo: 'consentimiento_datos', estado: 'pendiente' },
  ],
  items: [
    { id: 11, tipo: 'hoja_delincuencia', fechaEmision: '2026-01-10', fechaVencimiento: '2027-01-10', vencido: false, documentoId: 3,
      observacion: null, estado: 'registrado', fechaRegistro: '2026-01-11T10:00:00Z', motivoAnulacion: null, fechaAnulacion: null },
  ],
};

describe('Documentos de ingreso', () => {
  let http: HttpTestingController;
  function preparar(puedeEditar: boolean) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: Autorizacion, useValue: { tienePermiso: (p: string) => puedeEditar && p === 'expediente.editar' } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  }
  afterEach(() => http.verify());

  async function abrir() {
    const f = TestBed.createComponent(DocumentosIngresoComponent);
    f.componentRef.setInput('personaId', 7);
    const cambios: number[] = [];
    f.componentInstance.cambiado.subscribe(() => cambios.push(1));
    await f.whenStable();
    http.expectOne(`${api}/personas/7/documentos-ingreso`).flush(RESPUESTA);
    await tick(f);
    return { f, el: f.nativeElement as HTMLElement, cambios };
  }

  it('Carga_y_muestra_checklist_de_5_filas_e_items', async () => {
    preparar(true);
    const { el } = await abrir();
    expect(el.querySelectorAll('.checklist li').length).toBe(5);
    expect(el.textContent).toContain('Vigente');
    expect(el.textContent).toContain('Vencido');
    expect(el.textContent).toContain('Pendiente');
    expect(el.querySelectorAll('table.tbl tbody tr').length).toBe(1);
    expect(el.textContent).toContain('Hoja de delincuencia');
  });

  it('Registrar_hace_POST_con_FormData_y_emite_cambiado', async () => {
    preparar(true);
    const { f, el, cambios } = await abrir();
    const sel = el.querySelector<HTMLSelectElement>('#di-tipo')!;
    sel.value = 'juramentacion'; sel.dispatchEvent(new Event('change'));
    const fe = el.querySelector<HTMLInputElement>('#di-emision')!;
    fe.value = '2026-02-01'; fe.dispatchEvent(new Event('input'));
    await f.whenStable();
    el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const r = http.expectOne(`${api}/personas/7/documentos-ingreso`);
    expect(r.request.method).toBe('POST');
    expect(r.request.body instanceof FormData).toBe(true);
    expect((r.request.body as FormData).get('tipo')).toBe('juramentacion');
    expect((r.request.body as FormData).get('fechaEmision')).toBe('2026-02-01');
    r.flush({ id: 12 }, { status: 201, statusText: 'Created' });
    await tick(f);
    expect(cambios.length).toBe(1);
    http.expectOne(`${api}/personas/7/documentos-ingreso`).flush(RESPUESTA);
  });

  it('Sin_permiso_expediente_editar_no_hay_Registrar_ni_Anular', async () => {
    preparar(false);
    const { el } = await abrir();
    expect(el.querySelector('form')).toBeNull();
    expect(el.textContent).not.toContain('Anular');
    expect(el.textContent).not.toContain('Registrar');
  });

  it('Con_permiso_hay_Registrar_y_Anular', async () => {
    preparar(true);
    const { el } = await abrir();
    expect(el.querySelector('form')).not.toBeNull();
    expect(el.textContent).toContain('Anular');
  });
});
