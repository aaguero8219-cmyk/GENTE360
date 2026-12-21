import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ExpedienteApi } from './expediente.api';
import { ApiService } from './api';

describe('ExpedienteApi hoja de servicios', () => {
  let descargar: ReturnType<typeof vi.fn>;
  let svc: ExpedienteApi;
  beforeEach(() => {
    descargar = vi.fn().mockResolvedValue(undefined);
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ApiService, useValue: { descargar } }] });
    svc = TestBed.inject(ExpedienteApi);
  });

  it('descargarHistoricoXls_pide_el_xlsx_de_la_persona', async () => {
    await svc.descargarHistoricoXls(7);
    expect(descargar).toHaveBeenCalledWith('/personas/7/expediente/historico.xlsx', 'expediente-historico-7.xlsx');
  });

  it('descargarHistoricoPdf_pide_el_pdf_de_la_persona', async () => {
    await svc.descargarHistoricoPdf(7);
    expect(descargar).toHaveBeenCalledWith('/personas/7/expediente/historico.pdf', 'expediente-historico-7.pdf');
  });
});
