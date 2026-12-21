import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AtestadoRespaldosComponent } from './atestado-respaldos';
import { environment } from '@env/environment';

const api = environment.apiBase;

describe('Respaldos de atestado', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('Lista_los_respaldos_de_la_fila_filtrando_por_entidad', async () => {
    const f = TestBed.createComponent(AtestadoRespaldosComponent);
    f.componentRef.setInput('personaId', 7);
    f.componentRef.setInput('tipo', 'capacitacion');
    f.componentRef.setInput('atestadoId', 12);
    await f.whenStable();
    http.expectOne(`${api}/personas/7/documentos?entidadTipo=capacitaciones&entidadId=12`)
      .flush([{ id: 1, personaId: 7, nombre: 'diploma.pdf' }]);
    await new Promise(r => setTimeout(r));
    await f.whenStable();
    expect((f.nativeElement as HTMLElement).textContent).toContain('diploma.pdf');
  });
});
