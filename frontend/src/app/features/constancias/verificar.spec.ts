import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { VerificarComponent } from './verificar';
import { environment } from '@env/environment';

const api = environment.apiBase;
const tick = async (f: { whenStable(): Promise<unknown> }) => { await new Promise(r => setTimeout(r)); await f.whenStable(); };
const dato = (estado: string) => ({ institucion: 'IFAM', persona: 'Ana Mora', tipo: 'Laboral', fechaEmision: '2026-12-01T00:00:00Z', estado, huella: 'abc123' });

describe('Verificar', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ codigo: 'COD-1' }) } } }],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function abrir(status?: number, body: object | null = null) {
    const f = TestBed.createComponent(VerificarComponent);
    await f.whenStable();
    const req = http.expectOne(`${api}/publico/constancias/COD-1`);
    if (status) req.flush({}, { status, statusText: 'x' }); else req.flush(body);
    await tick(f);
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  it('pinta autentica', async () => {
    const el = await abrir(undefined, dato('Vigente'));
    expect(el.querySelector('#resultado-autentica')).toBeTruthy();
    expect(el.textContent).toContain('Ana Mora');
    expect(el.textContent).toContain('IFAM');
  });

  it('pinta anulada', async () => {
    const el = await abrir(undefined, dato('Anulada'));
    expect(el.querySelector('#resultado-anulada')).toBeTruthy();
    expect(el.querySelector('#resultado-autentica')).toBeNull();
  });

  it('pinta no encontrada en 404', async () => {
    const el = await abrir(404);
    expect(el.querySelector('#resultado-no-encontrada')).toBeTruthy();
  });
});
