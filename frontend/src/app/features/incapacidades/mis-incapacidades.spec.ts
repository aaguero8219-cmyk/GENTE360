import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MisIncapacidadesComponent } from './mis-incapacidades';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const inc = (id: number, estado: string) => ({
  id, personaId: 7, tipoIncapacidadId: 1, boleta: 'B-' + id, fechaInicio: '2026-12-01', fechaFin: '2026-12-10', dias: 10,
  diagnostico: null, incapacidadOrigenId: null, observacion: null, estado, fechaCreacion: '2026-11-30T10:00:00Z',
  fechaAnulacion: null, motivoAnulacion: null, periodoNoComputableId: null, tipoNombre: "Enfermedad desact", emisora: "CCSS",
});

describe('MisIncapacidades', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  const el = (f: { nativeElement: unknown }) => f.nativeElement as HTMLElement;

  it('Lista_las_incapacidades_propias_en_solo_lectura', async () => {
    const f = TestBed.createComponent(MisIncapacidadesComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/incapacidades`).flush([inc(1, 'Registrada'), inc(2, 'Anulada')]);
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('B-1');
    expect(el(f).textContent).toContain('Enfermedad desact (CCSS)');
    expect(el(f).textContent).toContain('01/12/2026');
    expect(el(f).textContent).toContain('Anulada');
    expect(el(f).querySelectorAll('button').length).toBe(0);
    expect(el(f).querySelector('form')).toBeNull();
  });

  it('Avisa_si_el_usuario_no_esta_ligado_a_persona', async () => {
    const f = TestBed.createComponent(MisIncapacidadesComponent);
    await f.whenStable();
    http.expectOne(`${api}/me/incapacidades`).flush({ error: 'x' }, { status: 409, statusText: 'Conflict' });
    await tick(f);
    f.detectChanges();
    expect(el(f).textContent).toContain('no est\u00e1 ligado a un funcionario');
  });
});
